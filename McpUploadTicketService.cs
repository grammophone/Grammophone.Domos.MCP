using System;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;

namespace Grammophone.Domos.MCP
{
	/// <summary>
	/// Issues and redeems upload tickets: capability URLs entitling the upload of one file,
	/// once, before they expire, on behalf of a user.
	/// </summary>
	/// <remarks>
	/// <para>
	/// MCP carries the intent of an upload, and a plain HTTP PUT to the ticket's URL carries the bytes.
	/// This keeps files out of the conversation, and the user's access token out of the command
	/// which uploads the file, such as curl run by an agent.
	/// </para>
	/// <para>
	/// Tickets are protected by ASP.NET Core data protection, so they cannot be forged or altered,
	/// and their expiration is enforced. Redeemed tickets are remembered in the <see cref="IDistributedCache"/>
	/// until they expire, so each ticket works once. With several server instances, the data protection keys
	/// and the distributed cache must be shared by all of them.
	/// </para>
	/// </remarks>
	public class McpUploadTicketService
	{
		#region Auxiliary classes

		/// <summary>
		/// The protected payload of a ticket.
		/// </summary>
		private class TicketPayload
		{
			public long UserID { get; set; }

			public long TargetID { get; set; }

			public string FileName { get; set; } = String.Empty;

			public string HandlerKey { get; set; } = String.Empty;

			public Guid Nonce { get; set; }
		}

		#endregion

		#region Constants

		/// <summary>
		/// The purpose of the data protector of the tickets.
		/// </summary>
		private const string ProtectorPurpose = "Grammophone.Domos.MCP.UploadTickets";

		/// <summary>
		/// The prefix of the cache keys of redeemed tickets.
		/// </summary>
		private const string RedeemedKeyPrefix = "Grammophone.Domos.MCP.UploadTickets.Redeemed:";

		#endregion

		#region Private fields

		private readonly ITimeLimitedDataProtector protector;

		private readonly IDistributedCache cache;

		private readonly IHttpContextAccessor httpContextAccessor;

		private readonly DomosMcpOptions options;

		private readonly McpUploadHandlerRegistry handlerRegistry;

		#endregion

		#region Construction

		/// <summary>
		/// Create.
		/// </summary>
		/// <param name="dataProtectionProvider">The data protection provider of the application.</param>
		/// <param name="cache">The cache which remembers the redeemed tickets.</param>
		/// <param name="httpContextAccessor">Accessor of the current request, used to compose the URLs of the tickets.</param>
		/// <param name="options">The options of the MCP server.</param>
		/// <param name="handlerRegistry">The registered upload handlers.</param>
		internal McpUploadTicketService(
			IDataProtectionProvider dataProtectionProvider,
			IDistributedCache cache,
			IHttpContextAccessor httpContextAccessor,
			IOptions<DomosMcpOptions> options,
			McpUploadHandlerRegistry handlerRegistry)
		{
			if (dataProtectionProvider == null) throw new ArgumentNullException(nameof(dataProtectionProvider));
			if (cache == null) throw new ArgumentNullException(nameof(cache));
			if (httpContextAccessor == null) throw new ArgumentNullException(nameof(httpContextAccessor));
			if (options == null) throw new ArgumentNullException(nameof(options));
			if (handlerRegistry == null) throw new ArgumentNullException(nameof(handlerRegistry));

			protector = dataProtectionProvider.CreateProtector(ProtectorPurpose).ToTimeLimitedDataProtector();
			this.cache = cache;
			this.httpContextAccessor = httpContextAccessor;
			this.options = options.Value;
			this.handlerRegistry = handlerRegistry;
		}

		#endregion

		#region Public methods

		/// <summary>
		/// Issue a ticket for an upload handler and get the URL where the file is uploaded with HTTP PUT.
		/// </summary>
		/// <typeparam name="H">The handler which will receive the file. Only this handler can redeem the ticket.</typeparam>
		/// <param name="userID">The ID of the user on whose behalf the file is uploaded.</param>
		/// <param name="targetID">The ID of the entity which receives the file, as interpreted by the handler.</param>
		/// <param name="fileName">The name of the file.</param>
		/// <returns>Returns the absolute URL of the upload, valid for <see cref="DomosMcpOptions.UploadTicketLifetime"/>.</returns>
		/// <exception cref="InvalidOperationException">
		/// Thrown when <typeparamref name="H"/> is not registered via
		/// <see cref="DomosMcpExtensions.WithDomosUploadHandler{H}(Microsoft.Extensions.DependencyInjection.IMcpServerBuilder)"/>,
		/// or when there is no current request.
		/// </exception>
		public Uri IssueUploadUri<H>(long userID, long targetID, string fileName)
			where H : class, IMcpUploadHandler
		{
			if (fileName == null) throw new ArgumentNullException(nameof(fileName));

			if (!handlerRegistry.IsRegistered(typeof(H)))
				throw new InvalidOperationException($"The upload handler '{typeof(H).FullName}' is not registered.");

			var request = httpContextAccessor.HttpContext?.Request
				?? throw new InvalidOperationException("Upload tickets can only be issued during a request.");

			var payload = new TicketPayload
			{
				UserID = userID,
				TargetID = targetID,
				FileName = fileName,
				HandlerKey = McpUploadHandlerRegistry.GetKey(typeof(H)),
				Nonce = Guid.NewGuid()
			};

			string ticket = protector.Protect(JsonSerializer.Serialize(payload), options.UploadTicketLifetime);

			// The ticket goes in the query string: it is longer than the 260 characters which HTTP.sys,
			// used by IIS, allows in a single segment of a URL path.
			return new Uri($"{request.Scheme}://{request.Host}{request.PathBase}{options.UploadPath}?ticket={Uri.EscapeDataString(ticket)}");
		}

		/// <summary>
		/// Redeem a ticket, if it is valid, unexpired and not redeemed before.
		/// </summary>
		/// <param name="ticket">The ticket, as found in the query string of the URL of the upload.</param>
		/// <param name="cancellationToken">Cancellation token.</param>
		/// <returns>Returns the contents of the ticket, or null when the ticket is not valid.</returns>
		public async Task<McpUploadTicket?> TryRedeemAsync(string ticket, CancellationToken cancellationToken = default)
		{
			if (ticket == null) throw new ArgumentNullException(nameof(ticket));

			TicketPayload? payload;
			DateTimeOffset expirationTime;

			try
			{
				payload = JsonSerializer.Deserialize<TicketPayload>(protector.Unprotect(ticket, out expirationTime));
			}
			catch (CryptographicException)
			{
				// Forged, altered or expired.
				return null;
			}
			catch (JsonException)
			{
				return null;
			}

			if (payload == null) return null;

			string redeemedKey = RedeemedKeyPrefix + payload.Nonce.ToString("N");

			if (await cache.GetAsync(redeemedKey, cancellationToken) != null) return null;

			await cache.SetAsync(
				redeemedKey,
				new byte[] { 1 },
				new DistributedCacheEntryOptions { AbsoluteExpiration = expirationTime },
				cancellationToken);

			return new McpUploadTicket
			{
				UserID = payload.UserID,
				TargetID = payload.TargetID,
				FileName = payload.FileName,
				ExpirationTime = expirationTime,
				HandlerKey = payload.HandlerKey
			};
		}

		#endregion
	}
}
