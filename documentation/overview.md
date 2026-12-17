# Overview

`Grammophone.Domos.MCP` lets a language model, running in an MCP host such as a desktop assistant or a coding agent, call the logic of a Domos application on behalf of a user.

The library adds no logic of its own. It is a thin adapter layer over the official MCP C# SDK, in the same position as controllers in `Grammophone.Domos.WebCore`: controllers speak HTTP to programs and browsers, MCP tools speak MCP to language models, and both call the same logic managers.

## How A Call Flows

1. The MCP host sends a JSON-RPC request, such as `tools/call`, to the single MCP endpoint, with a bearer access token.
2. The application's authentication scheme validates the token. The library's MCP authentication scheme only forwards authentication to it and handles the challenge.
3. The authorization policy of the endpoint requires an authenticated user and the configured scope.
4. The SDK dispatches the call to the tool method by the tool's name and binds the JSON arguments to the method's parameters.
5. The tool type is created per call, with the logic session injected. The logic session resolves its user from the authenticated principal.
6. The tool calls logic managers. Entity, manager and workflow security are enforced by the logic session as for any other caller.
7. The return value is serialized as structured content. A `UserException` is translated to a tool error carrying its message.

## Example

In a music-domain application, a record label administrator could ask an assistant: "Which albums of my label are waiting for release approval?" The assistant would call two tools of the application:

- `list_record_labels`, returning the labels where the user has a `RecordLabelAdministrator` disposition;
- `list_albums`, with the GUID of the chosen label, returning the albums and their workflow states.

The tools obtain a `RecordLabelCatalogManager` from the `MusicSession` for the chosen label. The session checks the disposition of the user against that label, exactly as it does for the web application.

## What The Library Provides

- Registration of the MCP server and its authorization, see [Server setup and authorization](server-setup-and-authorization.md).
- Conventions and helpers for tool types, see [Writing tools](writing-tools.md).
- Descriptions from resources, see [Descriptions](descriptions.md).
- Translation of user exceptions, see [Errors](errors.md).
- Serving skills, which tell models how to perform whole tasks with the tools, see [Skills](skills.md).
- Use of the same tools by a model driven in-process through an `IChatClient`, see [In-process tools](in-process-tools.md).

## What Stays In The Application

- The tool types and their models, which are specific to the domain.
- The authorization server: the registration of the scope and of the MCP clients.
- The decision where the MCP server is enabled, for example only in development until it is released.
