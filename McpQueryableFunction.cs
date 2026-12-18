using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Grammophone.Domos.MCP
{
	/// <summary>
	/// The function of a tool method marked with <see cref="McpQueryableAttribute"/>,
	/// the same for the MCP server and for models driven in-process.
	/// </summary>
	internal sealed class McpQueryableFunction : DelegatingAIFunction
	{
		#region Constants

		private const string FilterParameterName = "filter";

		private const string OrderByParameterName = "orderBy";

		private const string SkipParameterName = "skip";

		private const string TopParameterName = "top";

		#endregion

		#region Private fields

		private static readonly string[] shapingParameterNames =
			{ FilterParameterName, OrderByParameterName, SkipParameterName, TopParameterName };

		private readonly McpQueryableAttribute queryableAttribute;

		private readonly McpQueryShaper shaper;

		#endregion

		#region Construction

		private McpQueryableFunction(AIFunction innerFunction, McpQueryableAttribute queryableAttribute, McpQueryShaper shaper)
			: base(innerFunction)
		{
			this.queryableAttribute = queryableAttribute;
			this.shaper = shaper;

			this.JsonSchema = CreateParametersSchema();

			this.ReturnJsonSchema = AIJsonUtilities.CreateJsonSchema(
				shaper.PageType,
				serializerOptions: McpSerialization.ToolSerializerOptions);
		}

		#endregion

		#region Public properties

		/// <inheritdoc/>
		public override JsonElement JsonSchema { get; }

		/// <inheritdoc/>
		public override JsonElement? ReturnJsonSchema { get; }

		#endregion

		#region Public methods

		/// <summary>
		/// Create the function of a tool method, if it is marked with <see cref="McpQueryableAttribute"/>.
		/// </summary>
		/// <param name="method">The tool method.</param>
		/// <param name="targetProvider">Provides the instance of the tool type for a call. Not used for static methods.</param>
		/// <returns>Returns the function or null if the method is not marked.</returns>
		/// <exception cref="InvalidOperationException">
		/// Thrown when the method does not return a query, or when it has parameters with the names of the added ones.
		/// </exception>
		public static McpQueryableFunction? TryCreate(MethodInfo method, Func<AIFunctionArguments, object> targetProvider)
		{
			var queryableAttribute = method.GetCustomAttribute<McpQueryableAttribute>();

			if (queryableAttribute == null) return null;

			string methodName = $"{method.DeclaringType?.Name}.{method.Name}";

			var itemType = TryGetItemType(method.ReturnType)
				?? throw new InvalidOperationException(
					$"The method {methodName} is marked with {nameof(McpQueryableAttribute)} but does not return an IQueryable<T> or a task of it.");

			if (method.GetParameters().Any(p => shapingParameterNames.Contains(p.Name)))
				throw new InvalidOperationException(
					$"The method {methodName} is marked with {nameof(McpQueryableAttribute)}, which adds the parameters {String.Join(", ", shapingParameterNames)}. It cannot define them itself.");

			var options = new AIFunctionFactoryOptions
			{
				Name = method.GetCustomAttribute<McpServerToolAttribute>()?.Name ?? method.Name,
				SerializerOptions = McpSerialization.ToolSerializerOptions,
				// Keep the query as it is, to be shaped before it runs.
				MarshalResult = (result, _, _) => new ValueTask<object?>(result),
				ExcludeResultSchema = true
			};

			var innerFunction = method.IsStatic
				? AIFunctionFactory.Create(method, target: null, options)
				: AIFunctionFactory.Create(method, targetProvider, options);

			return new McpQueryableFunction(innerFunction, queryableAttribute, McpQueryShaper.Create(itemType));
		}

		#endregion

		#region Protected methods

		/// <inheritdoc/>
		protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
		{
			string? filter = GetArgument<string>(arguments, FilterParameterName);
			string? orderBy = GetArgument<string>(arguments, OrderByParameterName);
			int skip = GetArgument<int?>(arguments, SkipParameterName) ?? 0;
			int top = GetArgument<int?>(arguments, TopParameterName) ?? queryableAttribute.DefaultPageSize;

			if (skip < 0 || top < 0) throw new McpException(McpQueryableResources.NEGATIVE_PAGING);

			var innerArguments = new AIFunctionArguments(
				arguments.Where(a => !shapingParameterNames.Contains(a.Key)).ToDictionary(a => a.Key, a => a.Value))
			{
				Services = arguments.Services,
				Context = arguments.Context
			};

			object query = await base.InvokeCoreAsync(innerArguments, cancellationToken)
				?? throw new InvalidOperationException($"The tool '{this.Name}' returned no query.");

			object page = await shaper.GetPageAsync(
				query,
				filter,
				orderBy,
				skip,
				Math.Min(top, queryableAttribute.MaxPageSize),
				cancellationToken);

			return JsonSerializer.SerializeToElement(page, shaper.PageType, McpSerialization.ToolSerializerOptions);
		}

		#endregion

		#region Private methods

		private static Type? TryGetItemType(Type returnType)
		{
			if (returnType.IsGenericType)
			{
				var genericType = returnType.GetGenericTypeDefinition();

				if (genericType == typeof(Task<>) || genericType == typeof(ValueTask<>))
					returnType = returnType.GetGenericArguments()[0];
			}

			return returnType.GetInterfaces().Prepend(returnType)
				.FirstOrDefault(t => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IQueryable<>))
				?.GetGenericArguments()[0];
		}

		private static V? GetArgument<V>(AIFunctionArguments arguments, string name)
		{
			if (!arguments.TryGetValue(name, out object? value) || value == null) return default;

			if (value is V typedValue) return typedValue;

			try
			{
				var element = value is JsonElement jsonElement
					? jsonElement
					: JsonSerializer.SerializeToElement(value, McpSerialization.ToolSerializerOptions);

				return element.Deserialize<V>(McpSerialization.ToolSerializerOptions);
			}
			catch (JsonException exception)
			{
				throw new McpException(String.Format(McpQueryableResources.INVALID_ARGUMENT, name), exception);
			}
		}

		private JsonElement CreateParametersSchema()
		{
			var schema = JsonNode.Parse(this.InnerFunction.JsonSchema.GetRawText())!.AsObject();

			if (schema["properties"] is not JsonObject properties)
			{
				properties = new JsonObject();

				schema["properties"] = properties;
			}

			AddParameter(FilterParameterName, "string", String.Format(McpQueryableResources.Filter_Description, shaper.PropertiesDescription));
			AddParameter(OrderByParameterName, "string", McpQueryableResources.OrderBy_Description);
			AddParameter(SkipParameterName, "integer", McpQueryableResources.Skip_Description);
			AddParameter(
				TopParameterName,
				"integer",
				String.Format(McpQueryableResources.Top_Description, queryableAttribute.DefaultPageSize, queryableAttribute.MaxPageSize));

			return JsonSerializer.SerializeToElement(schema, McpSerialization.ToolSerializerOptions);

			void AddParameter(string name, string type, string description)
				=> properties[name] = new JsonObject
				{
					["description"] = description,
					["type"] = new JsonArray(type, "null"),
					["default"] = null
				};
		}

		#endregion
	}
}
