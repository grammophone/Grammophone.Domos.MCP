using System;

namespace Grammophone.Domos.MCP
{
	/// <summary>
	/// Marks an MCP tool method returning a query, to let the model shape it: the tool gains the optional parameters
	/// <c>filter</c>, <c>orderBy</c>, <c>skip</c> and <c>top</c>, and returns an <see cref="McpQueryPage{T}"/>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The method must return an <see cref="System.Linq.IQueryable{T}"/> of a flat model class, or a task of it.
	/// The filter and the ordering are in the OData syntax of $filter and $orderby, over the properties of the model class
	/// as they are named in JSON, and they are translated to SQL along with the query.
	/// </para>
	/// <para>
	/// The query returned by the method defines what the user may see: the model can only narrow it.
	/// It must be ordered, as its order applies when the model asks for none. The key of the model class
	/// must be marked with <see cref="System.ComponentModel.DataAnnotations.KeyAttribute"/>:
	/// it completes any ordering asked by the model, so that the pages are stable.
	/// </para>
	/// <para>
	/// The query runs after the method returns, so a tool type implementing <see cref="IDisposable"/>
	/// must not dispose what the query needs.
	/// </para>
	/// </remarks>
	[AttributeUsage(AttributeTargets.Method)]
	public sealed class McpQueryableAttribute : Attribute
	{
		/// <summary>
		/// The number of items in a page, when the model does not specify it. The default is 20.
		/// </summary>
		public int DefaultPageSize { get; set; } = 20;

		/// <summary>
		/// The maximum number of items in a page, to which any larger number asked is reduced. The default is 50.
		/// </summary>
		public int MaxPageSize { get; set; } = 50;
	}
}
