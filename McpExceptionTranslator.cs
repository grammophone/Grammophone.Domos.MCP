using System;
using Grammophone.Domos.Logic;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Grammophone.Domos.MCP
{
	/// <summary>
	/// Translates exceptions of the logic layer for MCP clients.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The MCP SDK returns the message of an <see cref="McpException"/> thrown by a tool
	/// to the client as a tool error, while any other exception yields a generic message,
	/// so that internal details do not leave the server.
	/// </para>
	/// <para>
	/// A <see cref="UserException"/> carries a message meant for the user by design,
	/// such as a validation failure, so it is translated to an <see cref="McpException"/>
	/// with the same message. The model can then explain it or correct the call.
	/// </para>
	/// </remarks>
	public static class McpExceptionTranslator
	{
		#region Public methods

		/// <summary>
		/// A tool call filter translating a <see cref="UserException"/> to an <see cref="McpException"/>.
		/// </summary>
		/// <param name="next">The next handler of the pipeline.</param>
		/// <returns>Returns the handler wrapping <paramref name="next"/>.</returns>
		public static McpRequestHandler<CallToolRequestParams, CallToolResult> TranslateUserExceptions(
			McpRequestHandler<CallToolRequestParams, CallToolResult> next)
		{
			if (next == null) throw new ArgumentNullException(nameof(next));

			return async (request, cancellationToken) =>
			{
				try
				{
					return await next(request, cancellationToken);
				}
				catch (UserException exception)
				{
					throw new McpException(exception.Message, exception);
				}
			};
		}

		#endregion
	}
}
