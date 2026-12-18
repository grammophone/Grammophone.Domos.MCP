using System;
using System.Collections.Generic;

namespace Grammophone.Domos.MCP
{
	/// <summary>
	/// A page of the results of a tool marked with <see cref="McpQueryableAttribute"/>.
	/// </summary>
	/// <typeparam name="T">The type of the items.</typeparam>
	[Serializable]
	public class McpQueryPage<T>
	{
		/// <summary>
		/// The number of all the items matching the filter, in all pages.
		/// </summary>
		[McpDescription(typeof(McpQueryableResources), nameof(McpQueryableResources.TotalCount_Description))]
		public required long TotalCount { get; init; }

		/// <summary>
		/// The items of the page.
		/// </summary>
		[McpDescription(typeof(McpQueryableResources), nameof(McpQueryableResources.Items_Description))]
		public required IReadOnlyList<T> Items { get; init; }
	}
}
