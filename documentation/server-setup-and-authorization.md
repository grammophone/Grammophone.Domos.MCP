# Server Setup And Authorization

## Registration

`AddDomosMcpServer` registers the MCP server, its authentication scheme and its authorization policy. It returns the SDK's `IMcpServerBuilder`, to which the application adds its tool types with `WithDomosTools<T>`:

```csharp
services.AddDomosMcpServer(options =>
{
	options.AuthenticationScheme = OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme;
	options.RequiredScope = "catalog";
	options.ResourceName = "Music";
})
.WithDomosTools<RecordLabelTools>()
.WithDomosTools<AlbumTools>();
```

The endpoint is mapped among the application's endpoints:

```csharp
app.UseEndpoints(endpoints =>
{
	endpoints.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");

	endpoints.MapDomosMcp();
});
```

The application decides whether to call these methods at all. A typical choice is a configuration setting, so that the MCP server is enabled in development and stays disabled elsewhere until it is released.

## Options

| Option | Purpose | Default |
|---|---|---|
| `AuthenticationScheme` | The scheme validating the bearer tokens of MCP clients. | required |
| `RequiredScope` | The OAuth scope an access token must carry. | required |
| `EndpointPath` | The path of the MCP endpoint. | `/mcp` |
| `ResourceName` | The human-readable name in the protected resource metadata. | none |
| `AuthorizationServer` | The issuer of the access tokens. | the origin of the request, with a trailing slash |
| `PolicyName` | The name of the authorization policy of the endpoint. | `DomosMcp` |
| `UploadPath` | The path of the upload endpoint, see [Uploads](uploads.md). | `/mcp/uploads` |
| `UploadTicketLifetime` | How long an upload ticket stays valid. | 15 minutes |

## What Gets Registered

- **The MCP server**, over stateless Streamable HTTP: each request is independent, with no session to keep between requests, which also suits servers behind load balancers.
- **Authorization filters** of the SDK, so that `[Authorize]` on tool types and methods is enforced, and tools a user is not authorized for are left out of the tool list.
- **The translation of user exceptions**, see [Errors](errors.md).
- **The MCP authentication scheme.** It forwards authentication to `AuthenticationScheme`, so the tokens are validated by the application's existing token validation. It handles the challenge: an unauthenticated request gets `401` with `WWW-Authenticate: Bearer resource_metadata="…"`. It also serves the protected resource metadata of RFC 9728 at `/.well-known/oauth-protected-resource`, through which MCP clients find the authorization server.
- **The authorization policy** of the endpoint: an authenticated user whose token carries `RequiredScope`. Tokens issued to other clients of the application, without that scope, cannot call MCP.
- **The upload ticket service**, with data protection, an in-memory distributed cache when none is registered, and the HTTP context accessor, see [Uploads](uploads.md).

## The Authorization Server

The library does not issue tokens. The application's authorization server must:

- **register the scope** given as `RequiredScope`;
- **register the MCP clients.** Clients running on the user's machine, such as desktop assistants and coding agents, are public clients: they use authorization code with PKCE and have no secret. Their redirect URIs are on `localhost`, at the port the client is configured with;
- **publish its metadata** at `/.well-known/oauth-authorization-server` or `/.well-known/openid-configuration`;
- **have an issuer identical to `AuthorizationServer`.** Clients compare the two exactly, including a trailing slash.

Dynamic client registration is not required. Hosts that support pre-registered clients are configured with the client ID, the callback port and the scope.

## Signing In And Consent

When the user is already signed in to the authorization server in the browser, and has consented to the client before, the authorization completes without any prompt. The user signs in and consents once; later connections are silent until the sign-in expires or the consent is revoked.

## The Logic Session

Tool types receive the logic session by injection. The session must resolve its user from the principal of the request. With `Grammophone.Domos.AspNetCore.Identity`, the user is resolved from the `NameIdentifier` claim, so the access tokens must carry it. The authorization middleware sets the principal of the request from the policy's scheme before the tool is called.
