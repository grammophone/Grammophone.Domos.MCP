using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Grammophone.DataAccess;
using Grammophone.DataAccess.QueryExtensions;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.AspNetCore.OData.Query.Validator;
using Microsoft.OData;
using Microsoft.OData.Edm;
using Microsoft.OData.ModelBuilder;
using Microsoft.OData.UriParser;
using ModelContextProtocol;

namespace Grammophone.Domos.MCP
{
	/// <summary>
	/// Applies the filter, the ordering and the paging asked by a model to the query of a tool
	/// marked with <see cref="McpQueryableAttribute"/>.
	/// </summary>
	internal abstract class McpQueryShaper
	{
		#region Public properties

		/// <summary>
		/// The type of the pages returned.
		/// </summary>
		public abstract Type PageType { get; }

		/// <summary>
		/// The names, the types and the descriptions of the properties available to filters and orderings, each on a new line.
		/// </summary>
		public abstract string PropertiesDescription { get; }

		#endregion

		#region Public methods

		/// <summary>
		/// Create for the items of a query.
		/// </summary>
		/// <param name="itemType">The type of the items of the query.</param>
		public static McpQueryShaper Create(Type itemType)
			=> (McpQueryShaper)Activator.CreateInstance(typeof(McpQueryShaper<>).MakeGenericType(itemType))!;

		/// <summary>
		/// Run a query and get the page asked.
		/// </summary>
		/// <param name="query">The query returned by the tool.</param>
		/// <param name="filter">The optional OData filter.</param>
		/// <param name="orderBy">The optional OData ordering.</param>
		/// <param name="skip">The number of items to skip.</param>
		/// <param name="top">The number of items to return.</param>
		/// <param name="cancellationToken">The cancellation token.</param>
		/// <returns>Returns an <see cref="McpQueryPage{T}"/>.</returns>
		/// <exception cref="McpException">Thrown when the filter or the ordering is not valid or not supported.</exception>
		public abstract Task<object> GetPageAsync(
			object query,
			string? filter,
			string? orderBy,
			int skip,
			int top,
			CancellationToken cancellationToken);

		#endregion
	}

	/// <summary>
	/// Implementation of <see cref="McpQueryShaper"/> for a type of items.
	/// </summary>
	/// <typeparam name="T">The type of the items.</typeparam>
	internal sealed class McpQueryShaper<T> : McpQueryShaper
		where T : class
	{
		#region Constants

		/// <summary>
		/// The maximum complexity of a filter, as a number of nodes of its expression tree.
		/// </summary>
		private const int MaxFilterNodeCount = 100;

		#endregion

		#region Private fields

		private readonly ODataQueryContext queryContext;

		private readonly IReadOnlyList<string> keyNames;

		#endregion

		#region Construction

		/// <summary>
		/// Create.
		/// </summary>
		public McpQueryShaper()
		{
			var propertyNames = GetPropertyNames();

			var modelBuilder = new ODataConventionModelBuilder();

			var entityType = modelBuilder.AddEntityType(typeof(T));

			// The messages of invalid filters mention the type, so don't reveal the name of the class.
			entityType.Namespace = "Query";
			entityType.Name = "Item";

			modelBuilder.AddEntitySet("Items", entityType);

			// The properties are discovered while the model is built, so name them as in JSON afterwards.
			modelBuilder.OnModelCreating = builder =>
			{
				foreach (var structuralType in builder.StructuralTypes)
				{
					foreach (var property in structuralType.Properties)
					{
						if (propertyNames.TryGetValue(property.PropertyInfo.Name, out string? name)) property.Name = name;
					}
				}
			};

			queryContext = new ODataQueryContext(modelBuilder.GetEdmModel(), typeof(T), null);

			queryContext.DefaultQueryConfigurations.EnableFilter = true;
			queryContext.DefaultQueryConfigurations.EnableOrderBy = true;

			keyNames = ((IEdmEntityType)queryContext.ElementType).Key().Select(p => p.Name).ToArray();

			this.PropertiesDescription = DescribeProperties(propertyNames);
		}

		#endregion

		#region Public properties

		/// <inheritdoc/>
		public override Type PageType => typeof(McpQueryPage<T>);

		/// <inheritdoc/>
		public override string PropertiesDescription { get; }

		#endregion

		#region Public methods

		/// <inheritdoc/>
		public override async Task<object> GetPageAsync(
			object query,
			string? filter,
			string? orderBy,
			int skip,
			int top,
			CancellationToken cancellationToken)
		{
			var shapedQuery = (IQueryable<T>)query;

			var settings = new ODataQuerySettings
			{
				// The library guesses this by recognizing the LINQ provider, which fails for the wrapped ones of Grammophone.DataAccess,
				// and SQL propagates nulls by itself. Only objects in memory need it.
				HandleNullPropagation = query is EnumerableQuery ? HandleNullPropagationOption.True : HandleNullPropagationOption.False,

				// Compare the dates as they are written. The default would convert them to the time zone of the server.
				TimeZone = TimeZoneInfo.Utc
			};

			try
			{
				if (!String.IsNullOrWhiteSpace(filter))
				{
					var filterOption = new FilterQueryOption(filter, queryContext, CreateParser("$filter", filter));

					filterOption.Validate(new ODataValidationSettings { MaxNodeCount = MaxFilterNodeCount });

					shapedQuery = (IQueryable<T>)filterOption.ApplyTo(shapedQuery, settings);
				}

				// Before ordering, so that the database does not order the items only to count them.
				var filteredQuery = shapedQuery;

				if (!String.IsNullOrWhiteSpace(orderBy))
				{
					shapedQuery = ApplyOrder(shapedQuery, orderBy, settings);
				}

				long totalCount = await CountAsync(filteredQuery, cancellationToken);

				var items = top > 0 && skip < totalCount
					? await ToArrayAsync(shapedQuery.Skip(skip).Take(top), cancellationToken)
					: Array.Empty<T>();

				return new McpQueryPage<T> { TotalCount = totalCount, Items = items };
			}
			catch (ODataException exception)
			{
				throw new McpException(String.Format(McpQueryableResources.INVALID_QUERY, exception.Message), exception);
			}
			catch (Exception exception) when (exception is NotSupportedException || exception is NotImplementedException)
			{
				// A function valid in OData but not translatable by the LINQ provider.
				throw new McpException(McpQueryableResources.UNSUPPORTED_QUERY, exception);
			}
		}

		#endregion

		#region Private methods

		private static Dictionary<string, string> GetPropertyNames()
			=> McpSerialization.ToolSerializerOptions.GetTypeInfo(typeof(T)).Properties
				.Where(p => p.AttributeProvider is PropertyInfo)
				.ToDictionary(p => ((PropertyInfo)p.AttributeProvider!).Name, p => p.Name);

		private static string DescribeProperties(IReadOnlyDictionary<string, string> propertyNames)
		{
			var descriptionBuilder = new StringBuilder();

			foreach (var property in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance))
			{
				if (!propertyNames.TryGetValue(property.Name, out string? name)) continue;

				// Not AppendLine, as the description must not depend on the operating system.
				descriptionBuilder.Append('\n');

				descriptionBuilder.Append($"- {name} ({GetTypeName(property.PropertyType)})");

				string? description = property.GetCustomAttribute<DescriptionAttribute>()?.Description;

				if (!String.IsNullOrEmpty(description)) descriptionBuilder.Append($": {description}");
			}

			return descriptionBuilder.ToString();
		}

		private static string GetTypeName(Type type)
		{
			var underlyingType = Nullable.GetUnderlyingType(type);

			if (underlyingType != null) return GetTypeName(underlyingType) + " or null";

			if (type.IsEnum) return "one of " + String.Join(", ", Enum.GetNames(type).Select(n => $"'{n}'"));

			if (type == typeof(Guid)) return "GUID";

			switch (Type.GetTypeCode(type))
			{
				case TypeCode.String: return "string";
				case TypeCode.Boolean: return "boolean";
				case TypeCode.DateTime: return "date";
				case TypeCode.Decimal:
				case TypeCode.Double:
				case TypeCode.Single: return "number";
				case TypeCode.Object: return type.Name;
				default: return "integer";
			}
		}

		private ODataQueryOptionParser CreateParser(string optionName, string value)
			=> new ODataQueryOptionParser(
				queryContext.Model,
				queryContext.ElementType,
				queryContext.NavigationSource,
				new Dictionary<string, string> { [optionName] = value })
			{
				// Lets enumeration values be written as plain strings, as they are in JSON.
				Resolver = new StringAsEnumResolver { EnableCaseInsensitive = true }
			};

		private IQueryable<T> ApplyOrder(IQueryable<T> query, string orderBy, ODataQuerySettings settings)
		{
			var orderByOption = CreateOrderByOption(orderBy);

			// Complete the ordering with the key, else items of equal order could be repeated or missed among pages.
			var orderedNames = orderByOption.OrderByNodes
				.OfType<OrderByPropertyNode>()
				.Select(n => n.Property.Name)
				.ToHashSet();

			var missingKeyNames = keyNames.Where(n => !orderedNames.Contains(n)).ToArray();

			if (missingKeyNames.Length > 0)
			{
				orderByOption = CreateOrderByOption(orderBy + "," + String.Join(",", missingKeyNames));
			}

			return orderByOption.ApplyTo(query, settings);
		}

		private OrderByQueryOption CreateOrderByOption(string orderBy)
		{
			var orderByOption = new OrderByQueryOption(orderBy, queryContext, CreateParser("$orderby", orderBy));

			orderByOption.Validate(new ODataValidationSettings());

			return orderByOption;
		}

		// Queries over objects in memory have no asynchronous execution.

		private static async Task<long> CountAsync(IQueryable<T> query, CancellationToken cancellationToken)
			=> query is IEntityQuery ? await query.LongCountAsync(cancellationToken) : query.LongCount();

		private static async Task<T[]> ToArrayAsync(IQueryable<T> query, CancellationToken cancellationToken)
			=> query is IEntityQuery ? await query.ToArrayAsync(cancellationToken) : query.ToArray();

		#endregion
	}
}
