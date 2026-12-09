using System;
using System.Threading.Tasks;
using Grammophone.Domos.Logic;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Grammophone.Domos.MCP
{
	/// <summary>
	/// The HTTP endpoint receiving the files uploaded with tickets.
	/// </summary>
	/// <remarks>
	/// The endpoint is anonymous: the ticket in the URL is the only credential.
	/// Responses are plain text, readable by a person or an agent running curl:
	/// <list type="bullet">
	/// <item>204 when the file was accepted,</item>
	/// <item>404 when the ticket is invalid, expired or already used,</item>
	/// <item>400 with the message of a <see cref="UserException"/> thrown by the handler,</item>
	/// <item>500 with a generic message for any other failure, which is logged.</item>
	/// </list>
	/// </remarks>
	internal static class McpUploadEndpoint
	{
		#region Public methods

		/// <summary>
		/// Handle an upload request.
		/// </summary>
		/// <param name="httpContext">The context of the request.</param>
		/// <param name="ticket">The ticket, from the query string.</param>
		public static async Task<IResult> HandleAsync(HttpContext httpContext, [FromQuery] string? ticket)
		{
			var services = httpContext.RequestServices;

			var ticketService = services.GetRequiredService<McpUploadTicketService>();

			var redeemedTicket = String.IsNullOrEmpty(ticket) ? null : await ticketService.TryRedeemAsync(ticket, httpContext.RequestAborted);

			if (redeemedTicket == null)
				return Results.Text("The upload ticket is invalid, expired or already used. Request a new one.", statusCode: StatusCodes.Status404NotFound);

			// The handler is the one the ticket was issued for, recorded inside its protected payload.
			var handlerType = services.GetRequiredService<McpUploadHandlerRegistry>().TryGetHandlerType(redeemedTicket.HandlerKey);

			if (handlerType == null)
				return Results.Text("The upload ticket is invalid, expired or already used. Request a new one.", statusCode: StatusCodes.Status404NotFound);

			var handler = (IMcpUploadHandler)services.GetRequiredService(handlerType);

			try
			{
				await handler.HandleAsync(redeemedTicket, httpContext.Request.Body, httpContext.Request.ContentType, httpContext.RequestAborted);
			}
			catch (UserException exception)
			{
				return Results.Text(exception.Message, statusCode: StatusCodes.Status400BadRequest);
			}
			catch (Exception exception) when (exception is not OperationCanceledException)
			{
				var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(McpUploadEndpoint));

				logger.LogError(exception, "Upload of '{FileName}' for target {TargetID} failed.", redeemedTicket.FileName, redeemedTicket.TargetID);

				return Results.Text("The upload failed.", statusCode: StatusCodes.Status500InternalServerError);
			}

			return Results.NoContent();
		}

		#endregion
	}
}
