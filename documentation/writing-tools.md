# Writing Tools

A tool type is a class marked with `[McpServerToolType]`, whose methods marked with `[McpServerTool]` are the tools. It looks like a controller, but it is not one: MCP has a single endpoint, and the SDK dispatches by the tool's name inside the JSON-RPC request, not by route.

## A Tool Type

```csharp
/// <summary>
/// MCP tools about the albums of record labels.
/// </summary>
[McpServerToolType]
public class AlbumTools
{
	#region Private fields

	private readonly MusicSession musicSession;

	#endregion

	#region Construction

	/// <summary>
	/// Create.
	/// </summary>
	/// <param name="musicSession">The logic session of the signed-in user.</param>
	public AlbumTools(MusicSession musicSession)
	{
		if (musicSession == null) throw new ArgumentNullException(nameof(musicSession));

		this.musicSession = musicSession;
	}

	#endregion

	#region Tools

	/// <summary>
	/// List the albums of a record label.
	/// </summary>
	[McpServerTool(
		Name = "list_albums",
		Title = "List albums",
		ReadOnly = true,
		Destructive = false,
		Idempotent = true,
		OpenWorld = false,
		UseStructuredContent = true)]
	[McpDescription(typeof(AlbumToolsResources), nameof(AlbumToolsResources.ListAlbums_Description))]
	public async Task<AlbumListModel> ListAlbumsAsync(
		[McpDescription(typeof(AlbumToolsResources), nameof(AlbumToolsResources.RecordLabelGuid_Description))] Guid recordLabelGuid)
	{
		var recordLabel = await RecordLabelFinder.GetAdministeredRecordLabelAsync(musicSession, recordLabelGuid);

		var catalogManager = musicSession.GetRecordLabelCatalogManager(recordLabel);

		// Query the albums through the manager and return the model.
	}

	#endregion
}
```

The tool type is created per call, with its constructor parameters resolved from the request's services.

## Annotations

The annotations tell the host how careful to be with a tool. A host may run read-only tools freely and ask the user before destructive ones.

- `ReadOnly`: the tool changes nothing.
- `Destructive`: the tool may delete or overwrite. Only meaningful when it is not read-only.
- `Idempotent`: calling it again with the same arguments has no further effect.
- `OpenWorld`: the tool reaches beyond the application, such as the web. Tools over the application's own data are not.

## Results

- **Return a model, not entities.** Models are classes of the tool layer with the properties the model needs, each with a description. Entities would expose internals and navigation properties.
- **Use structured content.** With `UseStructuredContent = true`, the result is sent as JSON with an output schema generated from the model's type.
- **Wrap lists in an object.** Structured content must be a JSON object, so a list is a property of a model, such as `AlbumListModel.Albums`.
- **Enumerations travel as names.** Register tool types with `WithDomosTools<T>`, which uses the library's serializer options: `"Released"` carries meaning for a model, `2` does not. The names also appear in the schemas as the allowed values.
- **Keep lists small.** A list result is read by the model in every conversation that needs it. Return what is needed to choose an item, and offer a second tool for the details of the chosen item.

## Queryable Tools

A list tool soon needs parameters: albums of a year, albums of a genre, the most expensive ones. Instead of inventing a small query language per tool, return a query and let the model shape it:

```csharp
[McpServerTool(
	Name = "query_albums",
	Title = "Query albums",
	ReadOnly = true,
	Destructive = false,
	Idempotent = true,
	OpenWorld = false,
	UseStructuredContent = true)]
[McpQueryable(MaxPageSize = 100)]
[McpDescription(typeof(AlbumToolsResources), nameof(AlbumToolsResources.QueryAlbums_Description))]
public async Task<IQueryable<AlbumSummaryModel>> QueryAlbumsAsync(
	[McpDescription(typeof(AlbumToolsResources), nameof(AlbumToolsResources.RecordLabelGuid_Description))] Guid recordLabelGuid)
{
	var recordLabel = await RecordLabelFinder.GetAdministeredRecordLabelAsync(musicSession, recordLabelGuid);

	var catalogManager = musicSession.GetRecordLabelCatalogManager(recordLabel);

	return from a in catalogManager.Albums
				 orderby a.ReleaseDate descending, a.ID descending
				 select new AlbumSummaryModel
				 {
					 AlbumID = a.ID,
					 Title = a.Title,
					 ReleaseDate = a.ReleaseDate,
					 Price = a.Price
				 };
}
```

`[McpQueryable]` adds four optional parameters to the tool:

- `filter` and `orderBy`, in the OData syntax of `$filter` and `$orderby`, which language models know well, such as `price lt 10 and contains(title,'blue')`. The names, types and descriptions of the model's properties are added to the description of `filter`, since many hosts don't show the output schema to the model.
- `skip` and `top`. The `DefaultPageSize` and `MaxPageSize` of the attribute are 20 and 50, unless specified. A larger `top` is reduced to the maximum.

The result is an `McpQueryPage<T>`, with the `items` of the page and the `totalCount` of all the items matching the filter. Filtering, ordering and paging all run in the database. No OData services need to be registered in the application.

Rules:

- **The query is the security boundary.** The model can only narrow what the method returns, so start from the managers of the logic session, as in any other tool.
- **Return a flat model, not entities.** Everything in it is open to filters, and nothing else is.
- **Order the query.** Its order applies when the model asks for none.
- **Mark the key of the model with `[Key]`.** It completes any ordering asked by the model, so that pages don't repeat or miss items of equal order.
- **Use `DateTime` for dates.** Entity Framework 6 cannot project to `DateOnly`. When only the date part is relevant, say so in the description of the property. Dates are compared as written, without any conversion between time zones.
- **Use it for reading only.** Give actions tools of their own, with explicit parameters.

Mistakes in a filter, such as an unknown property, return to the model as tool errors explaining them, and it can correct the call.

A date filter without a time, such as `releaseDate ge 2026-01-31`, is translated to arithmetic over the parts of the date, which cannot use an index on it. With a time, as in `2026-01-31T00:00:00Z`, it becomes a plain comparison. This matters only when the rest of the query does not already select few rows.

## Identifiers

Prefer the `Guid` of an entity as its identifier in tools. It is stable across databases and cannot be enumerated. Use the numeric ID only for entities without a GUID.

## Segregation

In a controller, the segregation of a request is implicit: an area or a route value tells which record label the request is about, and permission policies are checked by name.

In a tool, the segregation is explicit. The model passes the GUID of the segregated entity, such as `recordLabelGuid`, and the tool resolves it among the user's own dispositions, such as the `RecordLabelAdministrator` dispositions of the user. The managers obtained for that entity check the disposition, so permissions are enforced where the segregation is known.

A shared static helper class can resolve the segregated entity for all the tool types, throwing an `McpException` when the GUID is not one of the user's:

```csharp
internal static class RecordLabelFinder
{
	public static async Task<RecordLabel> GetAdministeredRecordLabelAsync(MusicSession musicSession, Guid recordLabelGuid)
	{
		// Find the label among the user's RecordLabelAdministrator dispositions,
		// else throw an McpException telling the model to call list_record_labels.
	}
}
```

`[Authorize(Policy = …)]` on a tool type or method suits permissions granted platform-wide by roles. Tools a user is not authorized for are left out of the tool list.

## Asynchronous Queries

Tools are asynchronous, so their queries are too. A query must not evaluate navigation properties of loaded entities that may not be loaded yet: Entity Framework 6 evaluates them as parameters when the query starts, and a lazy load at that moment fails with "A second operation started on this context". Read such values into local variables before building the query.
