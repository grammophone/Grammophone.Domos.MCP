using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore.Authentication;
using ModelContextProtocol.Authentication;

namespace Grammophone.Domos.MCP
{
	/// <summary>
	/// Registration of an MCP server over the logic of a Domos application.
	/// </summary>
	public static class DomosMcpExtensions
	{
		#region Public methods

		/// <summary>
		/// Register a stateless Streamable HTTP MCP server, whose bearer tokens are validated by an existing
		/// authentication scheme of the application.
		/// </summary>
		/// <param name="services">The services of the application.</param>
		/// <param name="configure">Configuration of the options of the server.</param>
		/// <returns>Returns the builder of the server, to which tool types are added via <see cref="WithDomosTools{T}(IMcpServerBuilder)"/>.</returns>
		/// <remarks>
		/// <para>
		/// The MCP authentication scheme forwards authentication to <see cref="DomosMcpOptions.AuthenticationScheme"/>.
		/// It handles the challenge, adding the location of the RFC 9728 protected resource metadata,
		/// and it serves that metadata.
		/// </para>
		/// <para>
		/// The authorization policy of the endpoint requires an authenticated user whose token carries
		/// <see cref="DomosMcpOptions.RequiredScope"/>. Authorization filters enforce <see cref="AuthorizeAttribute"/>
		/// on tools, and a <see cref="Grammophone.Domos.Logic.UserException"/> thrown by a tool is translated
		/// by <see cref="McpExceptionTranslator"/>.
		/// </para>
		/// </remarks>
		/// <exception cref="ArgumentException">
		/// Thrown when <see cref="DomosMcpOptions.AuthenticationScheme"/> or <see cref="DomosMcpOptions.RequiredScope"/> is not set.
		/// </exception>
		public static IMcpServerBuilder AddDomosMcpServer(this IServiceCollection services, Action<DomosMcpOptions> configure)
		{
			if (services == null) throw new ArgumentNullException(nameof(services));
			if (configure == null) throw new ArgumentNullException(nameof(configure));

			var options = new DomosMcpOptions();

			configure(options);

			if (String.IsNullOrEmpty(options.AuthenticationScheme))
				throw new ArgumentException($"The {nameof(DomosMcpOptions.AuthenticationScheme)} option is required.", nameof(configure));

			if (String.IsNullOrEmpty(options.RequiredScope))
				throw new ArgumentException($"The {nameof(DomosMcpOptions.RequiredScope)} option is required.", nameof(configure));

			services.Configure(configure);

			services.AddAuthentication()
				.AddMcp(mcpAuthenticationOptions =>
				{
					// Authentication is done by the application's scheme; this scheme handles the challenge and the resource metadata.
					mcpAuthenticationOptions.ForwardAuthenticate = options.AuthenticationScheme;

					mcpAuthenticationOptions.Events.OnResourceMetadataRequest = context =>
					{
						var request = context.HttpContext.Request;

						string baseURI = $"{request.Scheme}://{request.Host}{request.PathBase}";

						var resourceMetadata = new ProtectedResourceMetadata
						{
							Resource = baseURI + options.EndpointPath,
							ResourceName = options.ResourceName
						};

						// Must match the issuer of the authorization server exactly, including the trailing slash.
						resourceMetadata.AuthorizationServers.Add(options.AuthorizationServer?.ToString() ?? baseURI + "/");

						resourceMetadata.ScopesSupported.Add(options.RequiredScope);

						context.ResourceMetadata = resourceMetadata;

						return Task.CompletedTask;
					};
				});

			services.AddAuthorization(authorizationOptions =>
			{
				authorizationOptions.AddPolicy(options.PolicyName, policy => policy
					.AddAuthenticationSchemes(McpAuthenticationDefaults.AuthenticationScheme)
					.RequireAuthenticatedUser()
					.RequireAssertion(context => HasScope(context.User, options.RequiredScope)));
			});

			return services.AddMcpServer()
				.WithHttpTransport(transportOptions => transportOptions.Stateless = true)
				.AddAuthorizationFilters()
				.WithRequestFilters(filters => filters.AddCallToolFilter(McpExceptionTranslator.TranslateUserExceptions));
		}

		/// <summary>
		/// Add a tool type to an MCP server, serializing its results with <see cref="McpSerialization.ToolSerializerOptions"/>.
		/// </summary>
		/// <typeparam name="T">The tool type, marked with <see cref="ModelContextProtocol.Server.McpServerToolTypeAttribute"/>.</typeparam>
		/// <param name="builder">The builder of the server.</param>
		/// <returns>Returns the builder of the server.</returns>
		public static IMcpServerBuilder WithDomosTools<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T>(this IMcpServerBuilder builder)
		{
			if (builder == null) throw new ArgumentNullException(nameof(builder));

			return builder.WithTools<T>(McpSerialization.ToolSerializerOptions);
		}

		/// <summary>
		/// Map the endpoint of the MCP server registered by <see cref="AddDomosMcpServer(IServiceCollection, Action{DomosMcpOptions})"/>,
		/// under its authorization policy.
		/// </summary>
		/// <param name="endpoints">The endpoint route builder of the application.</param>
		/// <returns>Returns the convention builder of the endpoint.</returns>
		public static IEndpointConventionBuilder MapDomosMcp(this IEndpointRouteBuilder endpoints)
		{
			if (endpoints == null) throw new ArgumentNullException(nameof(endpoints));

			var options = endpoints.ServiceProvider.GetRequiredService<IOptions<DomosMcpOptions>>().Value;

			return endpoints.MapMcp(options.EndpointPath).RequireAuthorization(options.PolicyName);
		}

		#endregion

		#region Private methods

		/// <summary>
		/// Returns true when the principal carries a scope, either in a space-separated "scope" claim
		/// or in separate "scope" or "scp" claims.
		/// </summary>
		private static bool HasScope(System.Security.Claims.ClaimsPrincipal principal, string scope)
		{
			foreach (var claim in principal.Claims)
			{
				if (claim.Type != "scope" && claim.Type != "scp" && claim.Type != "oi_scp") continue;

				foreach (string value in claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
				{
					if (value == scope) return true;
				}
			}

			return false;
		}

		#endregion
	}
}
