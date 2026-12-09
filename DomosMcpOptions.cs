using System;

namespace Grammophone.Domos.MCP
{
	/// <summary>
	/// Options of an MCP server registered by
	/// <see cref="DomosMcpExtensions.AddDomosMcpServer(Microsoft.Extensions.DependencyInjection.IServiceCollection, Action{DomosMcpOptions})"/>.
	/// </summary>
	public class DomosMcpOptions
	{
		#region Public properties

		/// <summary>
		/// The authentication scheme which validates the bearer access tokens of MCP clients.
		/// Required.
		/// </summary>
		public string AuthenticationScheme { get; set; } = String.Empty;

		/// <summary>
		/// The OAuth scope which an access token must carry in order to call the MCP server.
		/// Required.
		/// </summary>
		public string RequiredScope { get; set; } = String.Empty;

		/// <summary>
		/// The path of the MCP endpoint. Default is "/mcp".
		/// </summary>
		public string EndpointPath { get; set; } = "/mcp";

		/// <summary>
		/// Optional human-readable name of the server in the protected resource metadata.
		/// </summary>
		public string? ResourceName { get; set; }

		/// <summary>
		/// The issuer of the access tokens. If null, the origin of the request is used, with a trailing slash.
		/// It must be identical to the issuer published by the authorization server, because clients compare them exactly.
		/// </summary>
		public Uri? AuthorizationServer { get; set; }

		/// <summary>
		/// The name of the authorization policy of the MCP endpoint. Default is "DomosMcp".
		/// </summary>
		public string PolicyName { get; set; } = "DomosMcp";

		/// <summary>
		/// The path under which files are uploaded with tickets, when an upload handler is registered
		/// via <see cref="DomosMcpExtensions.WithDomosUploadHandler{H}(Microsoft.Extensions.DependencyInjection.IMcpServerBuilder)"/>.
		/// Default is "/mcp/uploads".
		/// </summary>
		public string UploadPath { get; set; } = "/mcp/uploads";

		/// <summary>
		/// The time an upload ticket stays valid after it is issued. Default is 15 minutes.
		/// </summary>
		public TimeSpan UploadTicketLifetime { get; set; } = TimeSpan.FromMinutes(15);

		#endregion
	}
}
