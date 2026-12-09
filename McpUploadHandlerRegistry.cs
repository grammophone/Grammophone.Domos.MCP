using System;
using System.Collections.Concurrent;

namespace Grammophone.Domos.MCP
{
	/// <summary>
	/// The upload handlers registered via
	/// <see cref="DomosMcpExtensions.WithDomosUploadHandler{H}(Microsoft.Extensions.DependencyInjection.IMcpServerBuilder)"/>,
	/// keyed by the full names of their types.
	/// </summary>
	/// <remarks>
	/// A ticket records the key of the handler it was issued for, inside its protected payload,
	/// so a ticket is only ever redeemed by its own handler. Keys only come from protected tickets
	/// and are resolved among the registered types only.
	/// </remarks>
	internal sealed class McpUploadHandlerRegistry
	{
		#region Private fields

		private readonly ConcurrentDictionary<string, Type> handlerTypes = new ConcurrentDictionary<string, Type>();

		#endregion

		#region Public properties

		/// <summary>
		/// True when no handler is registered.
		/// </summary>
		public bool IsEmpty => handlerTypes.IsEmpty;

		#endregion

		#region Public methods

		/// <summary>
		/// Get the key of a handler type.
		/// </summary>
		public static string GetKey(Type handlerType)
		{
			if (handlerType == null) throw new ArgumentNullException(nameof(handlerType));

			return handlerType.FullName ?? handlerType.Name;
		}

		/// <summary>
		/// Register a handler type.
		/// </summary>
		public void Register(Type handlerType)
		{
			if (handlerType == null) throw new ArgumentNullException(nameof(handlerType));

			handlerTypes[GetKey(handlerType)] = handlerType;
		}

		/// <summary>
		/// Returns true when a handler type is registered.
		/// </summary>
		public bool IsRegistered(Type handlerType)
		{
			if (handlerType == null) throw new ArgumentNullException(nameof(handlerType));

			return handlerTypes.ContainsKey(GetKey(handlerType));
		}

		/// <summary>
		/// Get the handler type registered under a key, or null if there is none.
		/// </summary>
		public Type? TryGetHandlerType(string key)
		{
			if (key == null) throw new ArgumentNullException(nameof(key));

			return handlerTypes.TryGetValue(key, out var handlerType) ? handlerType : null;
		}

		#endregion
	}
}
