using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore.Authentication;
using ModelContextProtocol.Authentication;
using ModelContextProtocol.Extensions.Skills;
using ModelContextProtocol.Server;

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

			// Upload tickets: protected by data protection, remembered when redeemed, composed from the current request,
			// and bound to the handler they are issued for, among those registered via WithDomosUploadHandler.
			services.AddDataProtection();
			services.AddDistributedMemoryCache();
			services.AddHttpContextAccessor();

			var handlerRegistry = new McpUploadHandlerRegistry();

			services.AddSingleton(handlerRegistry);

			services.AddSingleton(serviceProvider => new McpUploadTicketService(
				serviceProvider.GetRequiredService<IDataProtectionProvider>(),
				serviceProvider.GetRequiredService<IDistributedCache>(),
				serviceProvider.GetRequiredService<IHttpContextAccessor>(),
				serviceProvider.GetRequiredService<IOptions<DomosMcpOptions>>(),
				handlerRegistry));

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
		/// <remarks>
		/// Tool methods marked with <see cref="McpQueryableAttribute"/> gain the parameters shaping their query.
		/// </remarks>
		public static IMcpServerBuilder WithDomosTools<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T>(this IMcpServerBuilder builder)
		{
			if (builder == null) throw new ArgumentNullException(nameof(builder));

			var methods = typeof(T)
				.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance)
				.Where(m => m.IsDefined(typeof(McpServerToolAttribute)))
				.ToArray();

			if (!methods.Any(m => m.IsDefined(typeof(McpQueryableAttribute))))
				return builder.WithTools<T>(McpSerialization.ToolSerializerOptions);

			// The SDK registers all the tool methods of a type or none, so register them one by one, as it does.
			foreach (var method in methods)
			{
				builder.Services.AddSingleton(serviceProvider => CreateTool(typeof(T), method, serviceProvider));
			}

			return builder;
		}

		/// <summary>
		/// Register a handler of the files uploaded with tickets issued for it by
		/// <see cref="McpUploadTicketService.IssueUploadUri{H}(long, long, string)"/>.
		/// Several handlers can be registered, each receiving only the files of its own tickets.
		/// <see cref="MapDomosMcp(IEndpointRouteBuilder)"/> maps the upload endpoint under
		/// <see cref="DomosMcpOptions.UploadPath"/> when at least one handler is registered.
		/// </summary>
		/// <typeparam name="H">The type of the handler, created per upload request.</typeparam>
		/// <param name="builder">The builder of the server.</param>
		/// <returns>Returns the builder of the server.</returns>
		/// <exception cref="InvalidOperationException">
		/// Thrown when the server was not registered via <see cref="AddDomosMcpServer(IServiceCollection, Action{DomosMcpOptions})"/>.
		/// </exception>
		public static IMcpServerBuilder WithDomosUploadHandler<H>(this IMcpServerBuilder builder)
			where H : class, IMcpUploadHandler
		{
			if (builder == null) throw new ArgumentNullException(nameof(builder));

			var handlerRegistry = builder.Services
				.Where(d => d.ServiceType == typeof(McpUploadHandlerRegistry))
				.Select(d => d.ImplementationInstance)
				.OfType<McpUploadHandlerRegistry>()
				.FirstOrDefault()
				?? throw new InvalidOperationException($"Upload handlers require the server to be registered via {nameof(AddDomosMcpServer)}.");

			handlerRegistry.Register(typeof(H));

			builder.Services.AddScoped<H>();

			return builder;
		}

		/// <summary>
		/// Serve an Agent Skill through the MCP Skills extension (SEP-2640), from text files embedded in an assembly.
		/// Hosts supporting the extension offer the skill to their model without any installation by the user.
		/// </summary>
		/// <param name="builder">The builder of the server.</param>
		/// <param name="assembly">The assembly containing the files of the skill as embedded resources.</param>
		/// <param name="resourceDirectory">
		/// The common prefix of the logical names of the embedded resources, such as "skills/release-planning".
		/// The rest of each name is the path of the file in the skill, using '/' as the separator.
		/// Exactly one file must be SKILL.md, whose frontmatter name must equal the last segment of the prefix.
		/// </param>
		/// <returns>Returns the builder of the server.</returns>
		/// <remarks>
		/// <para>
		/// Give the embedded resources logical names with '/' separators via the LogicalName metadata in the project file,
		/// because default manifest resource names flatten directories into dots.
		/// The files are read once, as UTF-8 text, and served together with the SHA-256 manifest the extension requires.
		/// A byte order mark is dropped, as the frontmatter must start the file.
		/// </para>
		/// <para>
		/// The skill and its files are served behind the same authorization as the tools.
		/// The SDK's Skills APIs are experimental, under the diagnostic MCPEXP005.
		/// </para>
		/// </remarks>
		/// <exception cref="InvalidOperationException">
		/// Thrown when no embedded resource of <paramref name="assembly"/> is under <paramref name="resourceDirectory"/>.
		/// </exception>
		/// <exception cref="ArgumentException">
		/// Thrown by the SDK when the files do not form a valid skill, for example when SKILL.md is missing
		/// or its frontmatter is malformed.
		/// </exception>
		public static IMcpServerBuilder WithDomosSkillFromResources(this IMcpServerBuilder builder, Assembly assembly, string resourceDirectory)
		{
			if (builder == null) throw new ArgumentNullException(nameof(builder));
			if (assembly == null) throw new ArgumentNullException(nameof(assembly));
			if (String.IsNullOrWhiteSpace(resourceDirectory)) throw new ArgumentException("The resource directory is required.", nameof(resourceDirectory));

			string prefix = resourceDirectory.TrimEnd('/') + "/";

#pragma warning disable MCPEXP005 // The Skills extension APIs are experimental.

			var files = new List<McpServerSkillFile>();

			foreach (string resourceName in assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)))
			{
				using var stream = assembly.GetManifestResourceStream(resourceName)!;
				using var reader = new StreamReader(stream, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);

				files.Add(McpServerSkillFile.FromText(resourceName.Substring(prefix.Length), reader.ReadToEnd(), null));
			}

			if (files.Count == 0)
				throw new InvalidOperationException($"The assembly {assembly.GetName().Name} has no embedded resources under '{prefix}'.");

			var package = McpServerSkillPackage.Create(files, null);

			return builder.WithSkillPackages(new[] { package });

#pragma warning restore MCPEXP005
		}

		/// <summary>
		/// Map the endpoint of the MCP server registered by <see cref="AddDomosMcpServer(IServiceCollection, Action{DomosMcpOptions})"/>,
		/// under its authorization policy, and, when upload handlers are registered, the anonymous upload endpoint
		/// accepting HTTP PUT at <see cref="DomosMcpOptions.UploadPath"/>?ticket=…, shared by all of them.
		/// </summary>
		/// <param name="endpoints">The endpoint route builder of the application.</param>
		/// <returns>Returns the convention builder of the MCP endpoint.</returns>
		public static IEndpointConventionBuilder MapDomosMcp(this IEndpointRouteBuilder endpoints)
		{
			if (endpoints == null) throw new ArgumentNullException(nameof(endpoints));

			var options = endpoints.ServiceProvider.GetRequiredService<IOptions<DomosMcpOptions>>().Value;

			var handlerRegistry = endpoints.ServiceProvider.GetRequiredService<McpUploadHandlerRegistry>();

			if (!handlerRegistry.IsEmpty)
			{
				// The ticket is the only credential of an upload, so the endpoint is anonymous.
				endpoints.MapPut(options.UploadPath, McpUploadEndpoint.HandleAsync).AllowAnonymous();
			}

			return endpoints.MapMcp(options.EndpointPath).RequireAuthorization(options.PolicyName);
		}

		#endregion

		#region Private methods

		/// <summary>
		/// Create the tool of a method, shaping its query if it is marked with <see cref="McpQueryableAttribute"/>.
		/// </summary>
		private static McpServerTool CreateTool(
			[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type toolType,
			MethodInfo method,
			IServiceProvider serviceProvider)
		{
			var options = new McpServerToolCreateOptions
			{
				Services = serviceProvider,
				SerializerOptions = McpSerialization.ToolSerializerOptions
			};

			var queryableFunction = McpQueryableFunction.TryCreate(
				method,
				arguments => ActivatorUtilities.CreateInstance(arguments.Services!, toolType));

			if (queryableFunction == null)
			{
				return method.IsStatic
					? McpServerTool.Create(method, target: null, options)
					: McpServerTool.Create(method, request => ActivatorUtilities.CreateInstance(request.Services!, toolType), options);
			}

			// The SDK reads the attributes only of tools created from methods.
			var toolAttribute = method.GetCustomAttribute<McpServerToolAttribute>()!;

			options.Title = toolAttribute.Title;
			options.ReadOnly = toolAttribute.ReadOnly;
			options.Destructive = toolAttribute.Destructive;
			options.Idempotent = toolAttribute.Idempotent;
			options.OpenWorld = toolAttribute.OpenWorld;
			options.UseStructuredContent = toolAttribute.UseStructuredContent;

			if (toolAttribute.UseStructuredContent) options.OutputSchema = queryableFunction.ReturnJsonSchema;

			// Includes any AuthorizeAttribute, which the authorization filters enforce.
			options.Metadata = toolType.GetCustomAttributes()
				.Concat(method.GetCustomAttributes())
				.Cast<object>()
				.Prepend(method)
				.ToArray();

			return McpServerTool.Create((AIFunction)queryableFunction, options);
		}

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
