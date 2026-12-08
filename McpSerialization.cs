using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol;

namespace Grammophone.Domos.MCP
{
	/// <summary>
	/// JSON serialization settings of the MCP tools.
	/// </summary>
	public static class McpSerialization
	{
		#region Private fields

		private static readonly JsonSerializerOptions toolSerializerOptions = CreateToolSerializerOptions();

		#endregion

		#region Public properties

		/// <summary>
		/// The serializer options of the tools: the SDK defaults, with enumerations written as their names.
		/// </summary>
		/// <remarks>
		/// Enumeration names such as "ConditionallyEligible" carry meaning for language models, while numbers do not.
		/// The names also appear in the generated JSON schemas as the allowed values.
		/// </remarks>
		public static JsonSerializerOptions ToolSerializerOptions => toolSerializerOptions;

		#endregion

		#region Private methods

		private static JsonSerializerOptions CreateToolSerializerOptions()
		{
			var options = new JsonSerializerOptions(McpJsonUtilities.DefaultOptions);

			options.Converters.Add(new JsonStringEnumConverter());

			options.MakeReadOnly();

			return options;
		}

		#endregion
	}
}
