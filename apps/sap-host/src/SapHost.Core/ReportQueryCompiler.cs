using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SapHost.Core
{
    public sealed class ReportQueryFilter
    {
        public ReportQueryFilter(string fieldId, string comparison, string value)
        {
            FieldId = fieldId;
            Comparison = comparison;
            Value = value;
        }

        public string FieldId { get; }
        public string Comparison { get; }
        public string Value { get; }
    }

    public sealed class ReportQueryDefinition
    {
        public ReportQueryDefinition(string sourceId, IReadOnlyList<string> columns,
            IReadOnlyList<ReportQueryFilter> filters, string sortBy, bool descending,
            IReadOnlyList<string> groupBy, bool includeCount, bool includeOnHandSum,
            IReadOnlyList<string> joins = null)
        {
            SourceId = sourceId;
            Columns = columns;
            Filters = filters;
            SortBy = sortBy;
            Descending = descending;
            GroupBy = groupBy;
            IncludeCount = includeCount;
            IncludeOnHandSum = includeOnHandSum;
            Joins = joins ?? new string[0];
        }

        public string SourceId { get; }
        public IReadOnlyList<string> Columns { get; }
        public IReadOnlyList<ReportQueryFilter> Filters { get; }
        public string SortBy { get; }
        public bool Descending { get; }
        public IReadOnlyList<string> GroupBy { get; }
        public bool IncludeCount { get; }
        public bool IncludeOnHandSum { get; }
        public IReadOnlyList<string> Joins { get; }
    }

    public sealed class CompiledReportQuery
    {
        public CompiledReportQuery(string sql, IReadOnlyList<string> resultFields)
        {
            Sql = sql;
            ResultFields = resultFields;
        }

        public string Sql { get; }
        public IReadOnlyList<string> ResultFields { get; }
    }

    public sealed class ReportQueryPage
    {
        public ReportQueryPage(IReadOnlyList<string> fields, IReadOnlyList<string[]> rows,
            int total, int page, int pageSize, long durationMs)
        {
            Fields = fields;
            Rows = rows;
            Total = total;
            Page = page;
            PageSize = pageSize;
            DurationMs = durationMs;
        }

        public IReadOnlyList<string> Fields { get; }
        public IReadOnlyList<string[]> Rows { get; }
        public int Total { get; }
        public int Page { get; }
        public int PageSize { get; }
        public long DurationMs { get; }
    }

    public static class ReportQueryLimits
    {
        public const int MaximumRows = 500;
        public const int SoftTimeoutMilliseconds = 5000;
        public const int MaximumCellCharacters = 512;
        public const int MaximumPageUtf8Bytes = 32000;

        public static bool ValidPage(int page, int pageSize) =>
            page >= 1 && page <= 34 && (pageSize == 15 || pageSize == 30);

        public static HostResult<ReportQueryPage> SelectPage(CompiledReportQuery query,
            IReadOnlyList<string[]> rows, int page, int pageSize, long durationMs)
        {
            if (query == null || rows == null || !ValidPage(page, pageSize)) return Invalid();
            if (durationMs > SoftTimeoutMilliseconds)
                return HostResult<ReportQueryPage>.Failure(new HostError(
                    HostErrorCode.Timeout, "The report query exceeded the accepted soft deadline.",
                    "REPORT_QUERY_SOFT_TIMEOUT"));
            if (rows.Count > MaximumRows)
                return HostResult<ReportQueryPage>.Failure(new HostError(
                    HostErrorCode.ResultTooLarge, "The report has more than 500 rows. Add filters.",
                    "REPORT_QUERY_ROW_LIMIT"));
            if (rows.Count > 0 && (page - 1) * pageSize >= rows.Count) return Invalid();
            int start = (page - 1) * pageSize;
            var selected = rows.Skip(start).Take(pageSize).ToArray();
            int byteCount = 0;
            foreach (string[] row in selected)
            {
                if (row == null || row.Length != query.ResultFields.Count) return Invalid();
                foreach (string value in row)
                {
                    if (value == null) continue;
                    if (value.Length > MaximumCellCharacters || value.Any(char.IsControl))
                        return HostResult<ReportQueryPage>.Failure(new HostError(
                            HostErrorCode.ResultTooLarge, "The report contains an oversized value.",
                            "REPORT_QUERY_CELL_LIMIT"));
                    byteCount += Encoding.UTF8.GetByteCount(value);
                    if (byteCount > MaximumPageUtf8Bytes)
                        return HostResult<ReportQueryPage>.Failure(new HostError(
                            HostErrorCode.ResultTooLarge, "The report page is too large.",
                            "REPORT_QUERY_PAGE_LIMIT"));
                }
            }
            return HostResult<ReportQueryPage>.Success(new ReportQueryPage(
                query.ResultFields, selected, rows.Count, page, pageSize, durationMs));
        }

        private static HostResult<ReportQueryPage> Invalid() =>
            HostResult<ReportQueryPage>.Failure(new HostError(
                HostErrorCode.InvalidInput, "The report page request is invalid.",
                "REPORT_QUERY_PAGE_INVALID"));
    }

    public static class ReportQueryCompiler
    {
        public const int MaximumReturnedRows = 500;
        private const int QueryRowLimit = MaximumReturnedRows + 1;

        private enum FieldKind { Text, Integer, Quantity, YesNo }

        private sealed class Field
        {
            public Field(string id, string expression, FieldKind kind, bool needsGroupJoin = false)
            {
                Id = id;
                Expression = expression;
                Kind = kind;
                NeedsGroupJoin = needsGroupJoin;
            }

            public string Id { get; }
            public string Expression { get; }
            public FieldKind Kind { get; }
            public bool NeedsGroupJoin { get; }
        }

        // SQL identifiers and the join predicate are fixed here; no request value
        // is accepted as a table, column, alias, or SQL fragment.
        private static readonly IReadOnlyDictionary<string, Field> ItemFields =
            new Dictionary<string, Field>(StringComparer.Ordinal)
            {
                { "itemCode", new Field("itemCode", "T0.[ItemCode]", FieldKind.Text) },
                { "itemName", new Field("itemName", "T0.[ItemName]", FieldKind.Text) },
                { "groupCode", new Field("groupCode", "T0.[ItmsGrpCod]", FieldKind.Integer) },
                { "groupName", new Field("groupName", "T1.[ItmsGrpNam]", FieldKind.Text, true) },
                { "inventoryUom", new Field("inventoryUom", "T0.[InvntryUom]", FieldKind.Text) },
                { "onHand", new Field("onHand", "T0.[OnHand]", FieldKind.Quantity) },
                { "salesItem", new Field("salesItem", "T0.[SellItem]", FieldKind.YesNo) },
                { "purchaseItem", new Field("purchaseItem", "T0.[PrchseItem]", FieldKind.YesNo) },
                { "inventoryItem", new Field("inventoryItem", "T0.[InvntItem]", FieldKind.YesNo) }
            };

        public static HostResult<CompiledReportQuery> Compile(ReportQueryDefinition definition)
        {
            if (definition == null || definition.SourceId != "items" ||
                definition.Columns == null || definition.Filters == null ||
                definition.GroupBy == null || definition.Joins == null || definition.Columns.Count < 1 ||
                definition.Columns.Count > 8 || definition.Filters.Count > 6 ||
                definition.GroupBy.Count > 3 || definition.Joins.Count > 1 ||
                definition.Joins.Any(id => id != "itemGroup") ||
                definition.Joins.Distinct(StringComparer.Ordinal).Count() != definition.Joins.Count ||
                definition.Columns.Distinct(StringComparer.Ordinal).Count() != definition.Columns.Count ||
                definition.GroupBy.Distinct(StringComparer.Ordinal).Count() != definition.GroupBy.Count ||
                definition.Columns.Any(id => id == null || !ItemFields.ContainsKey(id)) ||
                definition.GroupBy.Any(id => id == null || !ItemFields.ContainsKey(id)))
                return Invalid();

            bool grouped = definition.GroupBy.Count != 0;
            if (grouped)
            {
                if ((!definition.IncludeCount && !definition.IncludeOnHandSum) ||
                    !definition.Columns.SequenceEqual(definition.GroupBy, StringComparer.Ordinal))
                    return Invalid();
            }
            else if (definition.IncludeCount || definition.IncludeOnHandSum)
            {
                return Invalid();
            }

            var selected = definition.Columns.Select(id => ItemFields[id]).ToArray();
            var filterSql = new List<string>();
            bool needsGroupJoin = selected.Any(field => field.NeedsGroupJoin);
            foreach (ReportQueryFilter filter in definition.Filters)
            {
                if (filter == null || filter.FieldId == null ||
                    !ItemFields.TryGetValue(filter.FieldId, out Field field)) return Invalid();
                string predicate = CompileFilter(field, filter);
                if (predicate == null) return Invalid();
                filterSql.Add(predicate);
                needsGroupJoin |= field.NeedsGroupJoin;
            }
            if (definition.GroupBy.Any(id => ItemFields[id].NeedsGroupJoin)) needsGroupJoin = true;
            if (needsGroupJoin != definition.Joins.Contains("itemGroup")) return Invalid();

            string sortBy = definition.SortBy;
            bool sortIsAggregate = grouped &&
                ((sortBy == "rowCount" && definition.IncludeCount) ||
                 (sortBy == "onHandTotal" && definition.IncludeOnHandSum));
            if (!sortIsAggregate && (sortBy == null || !definition.Columns.Contains(sortBy)))
                return Invalid();

            var results = new List<string>(definition.Columns);
            var projection = selected.Select(field => field.Expression + " AS [" + field.Id + "]").ToList();
            if (definition.IncludeCount)
            {
                projection.Add("COUNT_BIG(*) AS [rowCount]");
                results.Add("rowCount");
            }
            if (definition.IncludeOnHandSum)
            {
                projection.Add("SUM(T0.[OnHand]) AS [onHandTotal]");
                results.Add("onHandTotal");
            }

            var sql = new StringBuilder("SELECT TOP ")
                .Append(QueryRowLimit.ToString(CultureInfo.InvariantCulture))
                .Append(' ').Append(string.Join(", ", projection))
                .Append(" FROM [OITM] T0");
            if (needsGroupJoin)
                sql.Append(" LEFT JOIN [OITB] T1 ON T1.[ItmsGrpCod] = T0.[ItmsGrpCod]");
            if (filterSql.Count != 0)
                sql.Append(" WHERE ").Append(string.Join(" AND ", filterSql));
            if (grouped)
                sql.Append(" GROUP BY ").Append(string.Join(", ", selected.Select(field => field.Expression)));
            sql.Append(" ORDER BY [").Append(sortBy).Append("]")
                .Append(definition.Descending ? " DESC" : " ASC");
            if (!grouped && sortBy != "itemCode") sql.Append(", T0.[ItemCode] ASC");
            else if (grouped && sortBy != definition.Columns[0])
                sql.Append(", [").Append(definition.Columns[0]).Append("] ASC");
            return HostResult<CompiledReportQuery>.Success(new CompiledReportQuery(sql.ToString(), results));
        }

        private static string CompileFilter(Field field, ReportQueryFilter filter)
        {
            if (string.IsNullOrWhiteSpace(filter.Value) || filter.Value.Length > 100 ||
                filter.Value.Any(char.IsControl) || !ValidUnicode(filter.Value)) return null;
            string literal;
            if (field.Kind == FieldKind.Text)
            {
                if (filter.Comparison != "eq") return null;
                literal = "N'" + filter.Value.Replace("'", "''") + "'";
            }
            else if (field.Kind == FieldKind.YesNo)
            {
                if (filter.Comparison != "eq" ||
                    (filter.Value != "yes" && filter.Value != "no")) return null;
                literal = filter.Value == "yes" ? "'Y'" : "'N'";
            }
            else
            {
                if (filter.Comparison != "eq" && filter.Comparison != "gte" && filter.Comparison != "lte")
                    return null;
                if (!decimal.TryParse(filter.Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out decimal number) || Math.Abs(number) > 1000000000m ||
                    (field.Kind == FieldKind.Integer && number != decimal.Truncate(number))) return null;
                literal = number.ToString(CultureInfo.InvariantCulture);
            }
            string comparison = filter.Comparison == "eq" ? " = " : filter.Comparison == "gte" ? " >= " : " <= ";
            return field.Expression + comparison + literal;
        }

        private static bool ValidUnicode(string text)
        {
            for (int index = 0; index < text.Length; index++)
            {
                if (char.IsHighSurrogate(text[index]))
                {
                    if (++index == text.Length || !char.IsLowSurrogate(text[index])) return false;
                }
                else if (char.IsLowSurrogate(text[index])) return false;
            }
            return true;
        }

        private static HostResult<CompiledReportQuery> Invalid() =>
            HostResult<CompiledReportQuery>.Failure(new HostError(
                HostErrorCode.InvalidInput,
                "The report query definition is not supported.",
                "REPORT_QUERY_INVALID"));
    }
}
