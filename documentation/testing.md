# Testing

Three kinds of tests cover an MCP server, from the fastest to the most complete.

## Schemas Without A Server

`McpServerTool.Create` builds a tool's definition from its method, exactly as the server does. A console or a unit test can print or assert the description, input schema and output schema of every tool, without running the server or signing in:

```csharp
foreach (var method in typeof(AlbumTools).GetMethods())
{
	if (method.GetCustomAttributes(typeof(McpServerToolAttribute), false).Length == 0) continue;

	var tool = McpServerTool.Create(
		method,
		_ => throw new NotSupportedException("Schema check only."),
		new McpServerToolCreateOptions { SerializerOptions = McpSerialization.ToolSerializerOptions });

	Console.WriteLine($"{tool.ProtocolTool.Name}: {tool.ProtocolTool.Description}");
	Console.WriteLine(tool.ProtocolTool.InputSchema);
	Console.WriteLine(tool.ProtocolTool.OutputSchema);
}
```

This checks that every resource key resolves, and shows what the model will read.

## Filters In Memory

An MCP server and client can talk through pipes, without HTTP. This runs the real SDK pipeline, with the filters, against test tools:

```csharp
var clientToServer = new Pipe();
var serverToClient = new Pipe();

var serverOptions = new McpServerOptions
{
	ToolCollection =
	[
		McpServerTool.Create((Func<string>)(() => throw new UserException("The album has no tracks.")), new() { Name = "user_exception" }),
	]
};

serverOptions.Filters.Request.CallToolFilters.Add(McpExceptionTranslator.TranslateUserExceptions);

await using var server = McpServer.Create(
	new StreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream()), serverOptions);

var serverTask = server.RunAsync();

await using var client = await McpClient.CreateAsync(
	new StreamClientTransport(clientToServer.Writer.AsStream(), serverToClient.Reader.AsStream()));

var result = await client.CallToolAsync("user_exception");

// result.IsError is true, and the text contains "The album has no tracks."
```

## End To End

A client of the SDK can sign in through the browser and call the tools of the running application:

```csharp
var transport = new HttpClientTransport(new HttpClientTransportOptions
{
	Endpoint = new Uri("https://music.example/mcp"),
	OAuth = new ClientOAuthOptions
	{
		ClientId = "test-client",
		RedirectUri = new Uri("http://localhost:33418/callback"),
		Scopes = ["catalog"],
		AuthorizationRedirectDelegate = HandleAuthorizationAsync
	}
});

await using var client = await McpClient.CreateAsync(
	transport,
	new McpClientOptions { InitializationTimeout = TimeSpan.FromMinutes(5) });
```

Points learned the hard way:

- **The initialization timeout includes the sign-in.** The default of about a minute is too short for a person signing in, so raise it.
- **Match the `state` of the callback.** The delegate listens on the redirect URI, opens the browser at the authorization URI, and must accept only the callback whose `state` equals the one in the authorization URI. Tabs left over from earlier attempts, and requests such as `/favicon.ico`, reach the same port.
- **Use the application's certificate.** The client validates the server certificate. A development server must present a certificate for its host name, as IIS Express does with a certificate bound to its port; Kestrel's default development certificate is for `localhost` only.
- **Look at the server log for generic tool errors.** A tool error without a message hides an unexpected exception; the server logs it with its stack trace.
