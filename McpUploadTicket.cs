using System;

namespace Grammophone.Domos.MCP
{
	/// <summary>
	/// The contents of a redeemed upload ticket, issued by <see cref="McpUploadTicketService"/>.
	/// </summary>
	/// <remarks>
	/// A ticket entitles its holder to upload one file to one target on behalf of one user,
	/// once, before it expires. Its meaning is given by the application's <see cref="IMcpUploadHandler"/>.
	/// </remarks>
	public class McpUploadTicket
	{
		#region Public properties

		/// <summary>
		/// The ID of the user on whose behalf the file is uploaded.
		/// </summary>
		public required long UserID { get; init; }

		/// <summary>
		/// The ID of the entity which receives the file, as interpreted by the application.
		/// </summary>
		public required long TargetID { get; init; }

		/// <summary>
		/// The name of the file.
		/// </summary>
		public required string FileName { get; init; }

		/// <summary>
		/// The time when the ticket expires.
		/// </summary>
		public required DateTimeOffset ExpirationTime { get; init; }

		#endregion

		#region Internal properties

		/// <summary>
		/// The key of the handler the ticket was issued for.
		/// </summary>
		internal string HandlerKey { get; init; } = String.Empty;

		#endregion
	}
}
