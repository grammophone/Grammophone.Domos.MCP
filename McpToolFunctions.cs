using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Grammophone.Domos.Logic;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Grammophone.Domos.MCP
{
	/// <summary>
	/// Exposes the methods of an MCP tool type as <see cref="AIFunction"/>s,
	/// for an AI model driven in-process through an <see cref="IChatClient"/> rather than over MCP.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The functions are the same tools that MCP clients see: same names, same descriptions,
	/// since <see cref="McpDescriptionAttribute"/> is a <see cref="System.ComponentModel.DescriptionAttribute"/>,
	/// and the same serialization, via <see cref="McpSerialization.ToolSerializerOptions"/>.
	/// </para>
	/// <para>
	/// The schema of the results is not part of the tool definitions sent to most models, unlike over MCP,
	/// so the properties of the results are appended to the description of each tool.
	/// When several tools of a type return the same, the first one by name describes it and the others refer to it.
	/// </para>
	/// <para>
	/// The tool type is instantiated from the given service provider, which should be the one of the request,
	/// so that the tools act on behalf of the user of the request.
	/// Create the functions per request and pass them in <see cref="ChatOptions.Tools"/>.
	/// </para>
	/// <para>
	/// Errors are reported to the model as they are over MCP, see <see cref="McpExceptionTranslator"/>:
	/// the message of a <see cref="UserException"/> or an <see cref="McpException"/> is returned to the model
	/// as the result of the call, while any other exception propagates,
	/// and function invocation reports only a generic failure to the model.
	/// </para>
	/// </remarks>
	public static class McpToolFunctions
	{
		#region Public methods

		/// <summary>
		/// Create the functions of the tool methods of a tool type.
		/// </summary>
		/// <typeparam name="T">
		/// The tool type, marked with <see cref="McpServerToolTypeAttribute"/>,
		/// whose tool methods are marked with <see cref="McpServerToolAttribute"/>.
		/// </typeparam>
		/// <param name="serviceProvider">The service provider of the request, for creating the tool type.</param>
		/// <returns>Returns one function per tool method, ordered by name.</returns>
		public static IReadOnlyList<AIFunction> Create<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T>(
			IServiceProvider serviceProvider)
			where T : class
		{
			if (serviceProvider == null) throw new ArgumentNullException(nameof(serviceProvider));

			var target = ActivatorUtilities.CreateInstance<T>(serviceProvider);

			var functions = new List<AIFunction>();

			var methods = typeof(T).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);

			foreach (var method in methods)
			{
				var toolAttribute = method.GetCustomAttribute<McpServerToolAttribute>();

				if (toolAttribute == null) continue;

				var queryableFunction = McpQueryableFunction.TryCreate(method, _ => target);

				if (queryableFunction != null)
				{
					functions.Add(queryableFunction);

					continue;
				}

				var function = AIFunctionFactory.Create(
					method,
					method.IsStatic ? null : target,
					new AIFunctionFactoryOptions
					{
						Name = toolAttribute.Name ?? method.Name,
						SerializerOptions = McpSerialization.ToolSerializerOptions
					});

				functions.Add(function);
			}

			// A stable order keeps the tool definitions byte-identical across requests, as prompt caching needs.
			functions.Sort((x, y) => String.CompareOrdinal(x.Name, y.Name));

			var toolNamesByResultDescription = new Dictionary<string, string>();

			return functions.ConvertAll<AIFunction>(f => new ToolFunction(f, GetDescription(f, toolNamesByResultDescription)));
		}

		#endregion

		#region Private methods

		/// <summary>
		/// Get the description of a tool, followed by the description of its results.
		/// </summary>
		/// <param name="function">The function of the tool.</param>
		/// <param name="toolNamesByResultDescription">The names of the tools whose results are described so far, updated by this method.</param>
		private static string GetDescription(AIFunction function, Dictionary<string, string> toolNamesByResultDescription)
		{
			// The properties of the items of a query are already in the description of its filter.
			bool includeNestedProperties = function is not McpQueryableFunction;

			string? resultDescription = McpResultDescriber.TryDescribe(function.ReturnJsonSchema, includeNestedProperties);

			if (resultDescription == null) return function.Description;

			if (toolNamesByResultDescription.TryGetValue(resultDescription, out string? toolName))
				return $"{function.Description}\n\nReturns the same properties as {toolName}.";

			toolNamesByResultDescription.Add(resultDescription, function.Name);

			return $"{function.Description}\n\nReturns:{resultDescription}";
		}

		#endregion

		#region Private classes

		/// <summary>
		/// Describes the results along with the tool, and returns the messages meant for the user or the model
		/// as call results, as the MCP server does.
		/// </summary>
		private sealed class ToolFunction : DelegatingAIFunction
		{
			public ToolFunction(AIFunction innerFunction, string description)
				: base(innerFunction)
			{
				this.Description = description;
			}

			public override string Description { get; }

			protected override async ValueTask<object?> InvokeCoreAsync(
				AIFunctionArguments arguments,
				CancellationToken cancellationToken)
			{
				try
				{
					return await base.InvokeCoreAsync(arguments, cancellationToken);
				}
				catch (UserException exception)
				{
					return DescribeError(exception.Message);
				}
				catch (McpException exception)
				{
					return DescribeError(exception.Message);
				}
			}

			private string DescribeError(string message) => $"An error occurred invoking '{this.Name}': {message}";
		}

		#endregion
	}
}
