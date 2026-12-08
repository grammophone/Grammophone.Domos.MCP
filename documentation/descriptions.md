# Descriptions

The descriptions of tools, parameters and model properties are the only documentation a language model has of an application. The model reads them in every conversation to decide which tool to call and how. Writing them is closer to writing instructions than to writing documentation.

## Descriptions From Resources

The MCP SDK generates schemas through `Microsoft.Extensions.AI`, which reads `System.ComponentModel.DescriptionAttribute`. `McpDescriptionAttribute` derives from it and reads the text from a resource, in the manner of `DisplayAttribute.ResourceType`:

```csharp
[McpDescription(typeof(AlbumModelResources), nameof(AlbumModelResources.ReleaseState_Description))]
public required AlbumReleaseState ReleaseState { get; init; }
```

This keeps the texts out of the code. Changing the wording of a description changes a resource, not code, and the code keeps short lines.

## Conventions

- **One resource file per class**, named after the class with the `Resources` suffix: `AlbumTools` has `AlbumToolsResources.resx`, `AlbumModel` has `AlbumModelResources.resx`.
- **Keys are `{Member}_Description`**: `ListAlbums_Description` for the `ListAlbumsAsync` tool, `RecordLabelGuid_Description` for its parameter, `ReleaseState_Description` for a model property.
- **Parameters go one per line**, each with its attribute:

```csharp
public async Task<AlbumDetailsModel> GetAlbumAsync(
	[McpDescription(typeof(AlbumToolsResources), nameof(AlbumToolsResources.RecordLabelGuid_Description))] Guid recordLabelGuid,
	[McpDescription(typeof(AlbumToolsResources), nameof(AlbumToolsResources.AlbumGuid_Description))] Guid albumGuid)
```

## Neutral Culture Only

The attribute reads the descriptions in the neutral culture, and the resources must have no culture-specific variants:

- the tool list should be the same for every user and stable within a conversation;
- wording changes are behaviour changes, so there should be one text to tune and test;
- models follow instructions reliably in English, and still answer the user in the user's own language.

Data returned by the tools, such as the names of albums, is a different matter: it is shown to the user, so it follows the user's preferred language.

## Writing Good Descriptions

- **Say when to use the tool**, not only what it does: "Call this first: the other catalog tools take the GUID of one of these record labels."
- **Name the source of each argument**: "The GUID of a record label returned by list_record_labels."
- **Explain the values of enumerations** and what each means for the user.
- **State the strategy** the model should follow where the domain has one, such as which kind of item to prefer.
- **Keep them short.** Every description is read in every conversation.

## Failing Fast

A wrong resource class or key throws `InvalidOperationException` when the description is first read, which happens when the server builds its tool list. A mistake shows at startup, not as a silently empty description.
