# Grammophone.Domos.MCP

`Grammophone.Domos.MCP` exposes the logic of Domos applications to language models through the Model Context Protocol (MCP).

It is a stack enhancer for ASP.NET Core Domos applications, in the manner of `Grammophone.Domos.WebCore`. It builds on the official MCP C# SDK. The tools of an application act through the injected logic session on behalf of the signed-in user, so entity, manager and workflow security apply to them unchanged.

## Main Features

- `AddDomosMcpServer` registers a stateless Streamable HTTP MCP server whose bearer tokens are validated by the application's existing authentication scheme, with RFC 9728 protected resource metadata, a required scope, authorization filters on tools and the translation of user exceptions.
- `MapDomosMcp` maps the MCP endpoint under the authorization policy of the server.
- `WithDomosTools<T>` registers tool types with the serializer options of the library, which write enumerations as their names.
- `McpExceptionTranslator` translates a `UserException` thrown by the logic layer to an `McpException`, so that its user-facing message reaches the model as a tool error.
- `McpQueryableAttribute` lets a tool return an `IQueryable`, which the model filters, orders and pages in the OData syntax, translated to SQL.
- `McpDescriptionAttribute` reads the descriptions of tools, parameters and models from resources, keeping them out of the code.
- `McpUploadTicketService` issues one-time upload URLs, and `IMcpUploadHandler` receives the files uploaded to them with plain HTTP `PUT`, keeping file contents out of the conversation.
- `McpToolFunctions` turns the same tool types into `AIFunction`s, for a model driven in-process through an `IChatClient`.

## Documentation

- [Overview](documentation/overview.md)
- [Server setup and authorization](documentation/server-setup-and-authorization.md)
- [Writing tools](documentation/writing-tools.md)
- [Descriptions](documentation/descriptions.md)
- [Errors](documentation/errors.md)
- [Uploads](documentation/uploads.md)
- [Skills](documentation/skills.md)
- [In-process tools](documentation/in-process-tools.md)
- [Testing](documentation/testing.md)

## Requirements

- .NET 8 or later, as required by the ASP.NET Core package of the MCP C# SDK.
- An authorization server issuing access tokens to MCP clients, and an ASP.NET Core authentication scheme validating them.
- A logic session resolving its user from the authenticated principal, such as the one supplied by `Grammophone.Domos.AspNetCore.Identity`.
