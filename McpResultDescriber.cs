using System;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Grammophone.Domos.MCP
{
	/// <summary>
	/// Describes the results of a tool in text, for models which are not given the schema of the results.
	/// </summary>
	internal static class McpResultDescriber
	{
		#region Public methods

		/// <summary>
		/// Describe the properties of the results of a tool, each on a new line.
		/// </summary>
		/// <param name="resultSchema">The JSON schema of the results, if any.</param>
		/// <param name="includeNestedProperties">
		/// If true, include the properties of nested objects and of the items of lists, else only the ones of the result itself.
		/// </param>
		/// <returns>Returns the description, or null when the result is not an object with properties.</returns>
		public static string? TryDescribe(JsonElement? resultSchema, bool includeNestedProperties)
		{
			if (resultSchema == null || !TryGetObject(resultSchema.Value, "properties", out var properties)) return null;

			// Line feeds only, as the description must not depend on the operating system.
			var descriptionBuilder = new StringBuilder();

			AppendProperties(descriptionBuilder, properties, 0, includeNestedProperties);

			return descriptionBuilder.ToString();
		}

		#endregion

		#region Private methods

		private static void AppendProperties(StringBuilder descriptionBuilder, JsonElement properties, int depth, bool includeNestedProperties)
		{
			foreach (var property in properties.EnumerateObject())
			{
				var schema = property.Value;

				descriptionBuilder.Append('\n').Append(' ', 2 * depth).Append($"- {property.Name} ({GetTypeName(schema)})");

				if (TryGetString(schema, "description", out string? description)) descriptionBuilder.Append($": {description}");

				if (!includeNestedProperties) continue;

				// A list describes the properties of its items.
				var objectSchema = TryGetObject(schema, "items", out var itemsSchema) ? itemsSchema : schema;

				if (TryGetObject(objectSchema, "properties", out var nestedProperties))
					AppendProperties(descriptionBuilder, nestedProperties, depth + 1, includeNestedProperties);
			}
		}

		private static string GetTypeName(JsonElement schema)
		{
			if (schema.ValueKind != JsonValueKind.Object) return "any";

			// The schema generator refers to a type already described instead of repeating it.
			if (TryGetString(schema, "$ref", out string? reference)) return "same as " + GetReferredName(reference!);

			if (schema.TryGetProperty("enum", out var values) && values.ValueKind == JsonValueKind.Array)
				return "one of " + String.Join(", ", values.EnumerateArray().Select(v => v.ToString() is { Length: > 0 } value ? value : "null"));

			if (!schema.TryGetProperty("type", out var type)) return "any";

			string typeName = type.ValueKind == JsonValueKind.Array
				? String.Join(" or ", type.EnumerateArray().Select(t => t.GetString()))
				: type.GetString() ?? "any";

			if (TryGetObject(schema, "items", out var itemsSchema)) typeName += " of " + GetTypeName(itemsSchema);

			return typeName;
		}

		/// <summary>
		/// Get the path of a reference such as "#/properties/albums/items" as it would be written in text, such as "albums items".
		/// </summary>
		private static string GetReferredName(string reference)
			=> String.Join(" ", reference.Split('/').Where(s => s != "#" && s != "properties"));

		private static bool TryGetObject(JsonElement element, string name, out JsonElement value)
		{
			value = default;

			return element.ValueKind == JsonValueKind.Object
				&& element.TryGetProperty(name, out value)
				&& value.ValueKind == JsonValueKind.Object;
		}

		private static bool TryGetString(JsonElement element, string name, out string? value)
		{
			value = element.ValueKind == JsonValueKind.Object
				&& element.TryGetProperty(name, out var property)
				&& property.ValueKind == JsonValueKind.String ? property.GetString() : null;

			return !String.IsNullOrEmpty(value);
		}

		#endregion
	}
}
