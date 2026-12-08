using System;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Resources;

namespace Grammophone.Domos.MCP
{
	/// <summary>
	/// A description for MCP tools, parameters and models, read from a resource,
	/// in the manner of <see cref="System.ComponentModel.DataAnnotations.DisplayAttribute.ResourceType"/>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The descriptions are instructions to language models and are always read in the neutral culture:
	/// the tool list must be the same for every user, and wording changes are behaviour changes.
	/// Do not add culture-specific resource files for them.
	/// </para>
	/// <para>
	/// The MCP SDK generates schemas through Microsoft.Extensions.AI, which reads
	/// <see cref="DescriptionAttribute.Description"/>, overridden here.
	/// </para>
	/// </remarks>
	[AttributeUsage(AttributeTargets.All)]
	public sealed class McpDescriptionAttribute : DescriptionAttribute
	{
		#region Private fields

		private readonly Lazy<string> lazyDescription;

		#endregion

		#region Construction

		/// <summary>
		/// Create.
		/// </summary>
		/// <param name="resourceType">The strongly-typed resource class.</param>
		/// <param name="resourceName">The name of the string resource.</param>
		public McpDescriptionAttribute(Type resourceType, string resourceName)
		{
			if (resourceType == null) throw new ArgumentNullException(nameof(resourceType));
			if (resourceName == null) throw new ArgumentNullException(nameof(resourceName));

			this.ResourceType = resourceType;
			this.ResourceName = resourceName;

			lazyDescription = new Lazy<string>(LoadDescription);
		}

		#endregion

		#region Public properties

		/// <summary>
		/// The strongly-typed resource class.
		/// </summary>
		public Type ResourceType { get; }

		/// <summary>
		/// The name of the string resource.
		/// </summary>
		public string ResourceName { get; }

		/// <summary>
		/// The description, read from the resource in the neutral culture.
		/// </summary>
		/// <exception cref="InvalidOperationException">
		/// Thrown when the resource class or the resource cannot be found.
		/// </exception>
		public override string Description => lazyDescription.Value;

		#endregion

		#region Private methods

		private string LoadDescription()
		{
			var resourceManagerProperty = this.ResourceType.GetProperty(
				"ResourceManager",
				BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

			if (resourceManagerProperty?.GetValue(null) is not ResourceManager resourceManager)
				throw new InvalidOperationException($"The type '{this.ResourceType.FullName}' is not a strongly-typed resource class.");

			return resourceManager.GetString(this.ResourceName, CultureInfo.InvariantCulture)
				?? throw new InvalidOperationException($"The resource '{this.ResourceName}' was not found in '{this.ResourceType.FullName}'.");
		}

		#endregion
	}
}
