using System;
using System.Collections.Generic;
using System.Linq;

namespace SapHost.Core
{
    public sealed class ItemCatalogSelection
    {
        public ItemCatalogSelection(IReadOnlyList<ItemCatalogEntry> items, int total)
        {
            Items = items;
            Total = total;
        }

        public IReadOnlyList<ItemCatalogEntry> Items { get; }
        public int Total { get; }
    }

    public static class ItemCatalog
    {
        public static HostResult<ItemCatalogSelection> Select(
            IReadOnlyList<ItemCatalogEntry> source, string query, string filterBy, string sortBy,
            bool descending, int page, int pageSize)
        {
            if (source == null || query == null || query.Length > 100 ||
                query.Any(char.IsControl) ||
                (filterBy != "all" && filterBy != "code" && filterBy != "name") ||
                (sortBy != "code" && sortBy != "name") ||
                page < 1 || (pageSize != 15 && pageSize != 30))
                return HostResult<ItemCatalogSelection>.Failure(new HostError(
                    HostErrorCode.InvalidInput, "Enter valid item list options.", "ITEM_LIST_OPTIONS_INVALID"));

            string term = query.Trim();
            IEnumerable<ItemCatalogEntry> filtered = source.Where(item =>
                (filterBy != "name" && item.ItemCode.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0) ||
                (filterBy != "code" && item.ItemName.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0));
            IOrderedEnumerable<ItemCatalogEntry> sorted = sortBy == "name"
                ? filtered.OrderBy(item => item.ItemName, StringComparer.OrdinalIgnoreCase)
                : filtered.OrderBy(item => item.ItemCode, StringComparer.OrdinalIgnoreCase);
            sorted = sortBy == "name"
                ? descending
                    ? filtered.OrderByDescending(item => item.ItemName, StringComparer.OrdinalIgnoreCase)
                    : sorted
                : descending
                    ? filtered.OrderByDescending(item => item.ItemCode, StringComparer.OrdinalIgnoreCase)
                    : sorted;
            sorted = sorted.ThenBy(item => item.ItemCode, StringComparer.Ordinal);
            var matching = sorted.ToList();
            long start = ((long)page - 1) * pageSize;
            IReadOnlyList<ItemCatalogEntry> selected = start >= matching.Count
                ? new ItemCatalogEntry[0]
                : matching.Skip((int)start).Take(pageSize).ToArray();
            return HostResult<ItemCatalogSelection>.Success(
                new ItemCatalogSelection(selected, matching.Count));
        }
    }
}
