# Uploads

Files do not travel inside MCP. A tool carries the intent of an upload and returns a one-time URL; the file itself is sent to that URL with a plain HTTP `PUT`. An agent with a shell, for example, runs:

```
curl --upload-file cover.jpg "https://music.example/mcp/uploads?ticket=CfDJ8…"
```

This keeps file contents out of the conversation, where they would cost context and could not be adjudicated or stored, and keeps the user's access token out of the command that uploads the file.

## Tickets

`McpUploadTicketService` issues and redeems upload tickets. A ticket entitles the upload of one file, to one target, through one handler, on behalf of one user:

- **It cannot be forged or altered.** It is protected by ASP.NET Core data protection.
- **It expires** after `DomosMcpOptions.UploadTicketLifetime`, 15 minutes by default.
- **It works once.** A redeemed ticket is remembered in the `IDistributedCache` until it expires.
- **It is bound to its handler.** Only the handler it was issued for receives its file.
- **It is the only credential of the upload.** The upload endpoint is anonymous, so tickets should not be written to logs.

With several server instances, the data protection keys and the distributed cache must be shared by all of them. `AddDomosMcpServer` registers an in-memory distributed cache only when the application has registered none.

## Issuing A Ticket From A Tool

A tool checks that the user may upload to the target, then issues the URL:

```csharp
[McpServerTool(
	Name = "begin_artwork_upload",
	Title = "Begin artwork upload",
	ReadOnly = false,
	Destructive = false,
	Idempotent = false,
	OpenWorld = false,
	UseStructuredContent = true)]
[McpDescription(typeof(AlbumToolsResources), nameof(AlbumToolsResources.BeginArtworkUpload_Description))]
public async Task<UploadModel> BeginArtworkUploadAsync(
	[McpDescription(typeof(AlbumToolsResources), nameof(AlbumToolsResources.RecordLabelGuid_Description))] Guid recordLabelGuid,
	[McpDescription(typeof(AlbumToolsResources), nameof(AlbumToolsResources.AlbumID_Description))] long albumID,
	[McpDescription(typeof(AlbumToolsResources), nameof(AlbumToolsResources.FileName_Description))] string fileName)
{
	var recordLabel = await RecordLabelFinder.GetAdministeredRecordLabelAsync(musicSession, recordLabelGuid);

	var catalogManager = musicSession.GetRecordLabelCatalogManager(recordLabel);

	var album = await catalogManager.GetAlbumForEditAsync(albumID);

	var uploadUri = ticketService.IssueUploadUri<AlbumArtworkUploadHandler>(musicSession.User.ID, album.ID, fileName);

	return new UploadModel { UploadUri = uploadUri, FileName = fileName };
}
```

The tool type receives `McpUploadTicketService` by injection, next to the logic session. The type argument names the handler which will receive the file; issuing a ticket for a handler that is not registered throws `InvalidOperationException`.

## Receiving The File

The application implements `IMcpUploadHandler` and registers it with `WithDomosUploadHandler<H>()`. `MapDomosMcp` then also maps `PUT {UploadPath}?ticket=…`, by default `/mcp/uploads?ticket=…`.

The ticket travels in the query string, not in the path: a protected ticket is longer than the 260 characters that HTTP.sys, used by IIS, allows in a single segment of a URL path, and HTTP.sys rejects such a request before ASP.NET Core sees it.

An application can register several handlers, for example one for album artwork and one for liner notes:

```csharp
services.AddDomosMcpServer(options => { … })
.WithDomosTools<AlbumTools>()
.WithDomosUploadHandler<AlbumArtworkUploadHandler>()
.WithDomosUploadHandler<LinerNotesUploadHandler>();
```

They share the one upload endpoint. Each ticket records, inside its protected payload, the handler it was issued for, and the endpoint passes the file to that handler only. A ticket issued for artwork can never deliver liner notes, and a ticket whose handler is no longer registered, for example after a deployment, is answered with `404`.

The upload request carries no access token, so the session injected into the request is anonymous. The handler acts on behalf of the ticket's user by creating a session for that user:

```csharp
public class AlbumArtworkUploadHandler : IMcpUploadHandler
{
	public async Task HandleAsync(McpUploadTicket ticket, Stream content, string? contentType, CancellationToken cancellationToken)
	{
		using (var musicSession = new MusicSession(u => u.ID == ticket.UserID))
		{
			byte[] fileContent = await ReadValidatedContentAsync(content, cancellationToken);

			// Find the album through the managers of the session, as the tool did, and attach the file.
		}
	}
}
```

The session enforces the user's permissions again, so a ticket cannot do more than its user could at the time of the upload.

## Responses

The responses of the upload endpoint are plain text, readable by a person or an agent:

| Status | When |
|---|---|
| `204 No Content` | the file was accepted |
| `404 Not Found` | the ticket is invalid, expired or already used |
| `400 Bad Request` | the handler threw a `UserException`; its message is the body |
| `500 Internal Server Error` | any other failure, which is logged; the body is a generic message |

## Validating Files

Validate size and type in the handler, before storing anything, and do not trust the declared content type or the file's extension. Check the leading bytes of the content, its signature, against the formats the application accepts, such as `%PDF` for PDF and `FF D8 FF` for JPEG.
