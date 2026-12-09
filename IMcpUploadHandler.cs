using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Grammophone.Domos.MCP
{
	/// <summary>
	/// Receives the files uploaded with tickets issued for it by
	/// <see cref="McpUploadTicketService.IssueUploadUri{H}(long, long, string)"/>.
	/// Implemented by the application and registered via
	/// <see cref="DomosMcpExtensions.WithDomosUploadHandler{H}(Microsoft.Extensions.DependencyInjection.IMcpServerBuilder)"/>.
	/// </summary>
	/// <remarks>
	/// The upload request carries no access token: the ticket is its only credential.
	/// So the handler must act on behalf of <see cref="McpUploadTicket.UserID"/>,
	/// typically by creating a logic session for that user, and not through the injected session of the request,
	/// which is anonymous.
	/// </remarks>
	public interface IMcpUploadHandler
	{
		/// <summary>
		/// Handle an uploaded file.
		/// </summary>
		/// <param name="ticket">The redeemed ticket of the upload.</param>
		/// <param name="content">The content of the file.</param>
		/// <param name="contentType">The content type declared by the client, if any.</param>
		/// <param name="cancellationToken">Cancellation token.</param>
		/// <exception cref="Grammophone.Domos.Logic.UserException">
		/// Thrown when the file is not acceptable. Its message is returned to the client with status 400.
		/// </exception>
		Task HandleAsync(McpUploadTicket ticket, Stream content, string? contentType, CancellationToken cancellationToken);
	}
}
