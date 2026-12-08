# Errors

## How The SDK Reports Errors

A failed tool call is not an HTTP error. The HTTP response is `200 OK`, the JSON-RPC response is a normal result, and the result is a `CallToolResult` with `isError: true` and a text explaining the failure. The model reads it and can explain it or correct its call.

What the text says depends on the exception thrown by the tool:

| Exception | Text of the tool error |
|---|---|
| `McpException` | its message, after "An error occurred invoking '…':" |
| any other exception | only "An error occurred invoking '…'." |

Internal details, such as database errors, never leave the server.

Problems of the protocol itself, such as an unknown tool name or a malformed request, are reported as JSON-RPC errors instead. HTTP errors come only from the layers in front of MCP: `401` and `403` from authentication and authorization.

## User Exceptions

In Domos, a `UserException` carries a message meant for the user by design, such as a validation failure. ASP.NET Core and MVC filters of `Grammophone.Domos.WebCore` turn an uncaught `UserException` into a `UserErrorModel` for AJAX calls.

`McpExceptionTranslator` does the same for MCP. `AddDomosMcpServer` registers it as a filter of tool calls, which rethrows a `UserException` as an `McpException` with the same message, keeping the original as the inner exception. Every other exception passes through unchanged.

So the logic layer decides, in one place, which failures users should hear about, through any door. A `UserException` thrown by a workflow action, for example because an album has no tracks when it is submitted for release approval, reaches the model with its message, and the model can tell the user what to fix.

## Errors Raised By Tools

A tool that detects a problem with its arguments throws an `McpException` with a message for the model. The message should say how to correct the call:

```csharp
throw new McpException(String.Format(RecordLabelFinderResources.RECORD_LABEL_NOT_FOUND, recordLabelGuid));
```

with the resource text: "The user administers no record label with GUID {0}. Call list_record_labels to get the GUIDs of the user's record labels."

Messages of tools are read by models, so, like descriptions, they come from resources in the neutral culture.
