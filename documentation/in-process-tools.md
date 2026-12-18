# In-Process Tools

The same tool types can serve a language model that the application drives itself, through an `IChatClient` of `Microsoft.Extensions.AI`, for example an assistant built into the application's own pages. No MCP is involved then: the model's tool calls are invoked in-process.

`McpToolFunctions.Create<T>` turns the tool methods of a tool type into `AIFunction`s:

- **Names** come from `[McpServerTool(Name = ...)]`, so the model sees the same tool names as over MCP.
- **Descriptions** come from the `McpDescription` attributes of the methods and their parameters, because `McpDescriptionAttribute` is a `DescriptionAttribute`, which `AIFunctionFactory` reads.
- **Serialization** uses `McpSerialization.ToolSerializerOptions`, writing enumerations as their names.
- **Results** are described in the description of each tool. Over MCP, the descriptions of the result's properties travel in the output schema, but the tool definitions of most model providers have no place for one, and the model would see only property names and values. So the properties are appended to the description, with their names, types and descriptions, under "Returns:". When several tools of a tool type return the same model, the first one by name describes it and the others refer to it, so keep them together when listing only some of the tools.
- **Queryable tools**, marked with `[McpQueryable]`, have the same added parameters and return the same pages as over MCP, see [Writing tools](writing-tools.md#queryable-tools).
- **Errors** reach the model as they do over MCP, see [Errors](errors.md): the message of a `UserException` or an `McpException` becomes the result of the call, in the SDK's wording, "An error occurred invoking '…': …". Any other exception propagates, and function invocation reports only a generic failure to the model.

## Per Request

A tool type acts on behalf of the user of its logic session, so the functions are created per request, from the request's service provider, and passed with the request rather than registered with the chat client:

```csharp
var services = this.HttpContext.RequestServices;

var tools = new List<AITool>();

tools.AddRange(McpToolFunctions.Create<RecordLabelTools>(services));
tools.AddRange(McpToolFunctions.Create<AlbumTools>(services));

var response = await chatClient.GetResponseAsync(messages, new ChatOptions { Tools = tools });
```

The chat client itself is a singleton, with function invocation in its pipeline:

```csharp
services.AddSingleton<IChatClient>(serviceProvider =>
	CreateProviderChatClient(serviceProvider)
		.AsBuilder()
		.UseFunctionInvocation()
		.Build(serviceProvider));
```

## Keep Protocol-Specific Tools Apart

A tool type is created with all its constructor dependencies, even if the model calls only some of its tools. Tools which make sense only over MCP, such as one issuing upload tickets for clients that can't send files in the conversation, need services which exist only when the MCP server is registered. Put such tools in a tool type of their own, for example `AlbumArtworkUploadTools` beside `AlbumTools`. The MCP server registers both, and an in-process assistant lists only the one it can use, adding tools of its own where its user interface offers a better way, such as files attached in the page.
