using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using SapHost.Core;

namespace SapHost.Sdk
{
    public sealed partial class SapSdkSession
    {
        public HostResult<ReportQueryPage> ExecuteReportQuery(ReportQueryDefinition definition,
            int page, int pageSize)
        {
            dispatcher.AssertAccess();
            HostResult<CompiledReportQuery> compiled = ReportQueryCompiler.Compile(definition);
            if (!compiled.IsSuccess) return HostResult<ReportQueryPage>.Failure(compiled.Error);
            if (!ReportQueryLimits.ValidPage(page, pageSize))
                return HostResult<ReportQueryPage>.Failure(new HostError(
                    HostErrorCode.InvalidInput, "The report page request is invalid.",
                    "REPORT_QUERY_PAGE_INVALID"));
            if (!HasUsableCompany()) return NotConnected<ReportQueryPage>();

            SAPbobsCOM.Recordset recordset = null;
            SAPbobsCOM.Fields fields = null;
            var fieldReferences = new List<SAPbobsCOM.Field>();
            var timer = Stopwatch.StartNew();
            try
            {
                if (!string.Equals(diCompany.CompanyDB, boundCompany, StringComparison.Ordinal))
                    return CompanyNotAuthorized<ReportQueryPage>();
                if (!diCompany.DbServerType.ToString().StartsWith("dst_MSSQL", StringComparison.Ordinal))
                    return HostResult<ReportQueryPage>.Failure(new HostError(
                        HostErrorCode.AccessDenied,
                        "Report queries are available only for verified SQL Server companies.",
                        "REPORT_QUERY_DIALECT_UNSUPPORTED"));

                recordset = (SAPbobsCOM.Recordset)diCompany.GetBusinessObject(
                    SAPbobsCOM.BoObjectTypes.BoRecordset);
                // The compiler is the only source of SQL passed to DoQuery.
                recordset.DoQuery(compiled.Value.Sql);
                if (timer.ElapsedMilliseconds > ReportQueryLimits.SoftTimeoutMilliseconds)
                    return SoftTimeout();
                fields = recordset.Fields;
                if (fields.Count != compiled.Value.ResultFields.Count)
                    return HostResult<ReportQueryPage>.Failure(new HostError(
                        HostErrorCode.SdkError, "SAP returned unexpected report columns.",
                        "SDK_REPORT_COLUMN_MISMATCH"));
                for (int index = 0; index < fields.Count; index++)
                    fieldReferences.Add(fields.Item(index));

                var rows = new List<string[]>();
                while (!recordset.EoF)
                {
                    if (timer.ElapsedMilliseconds > ReportQueryLimits.SoftTimeoutMilliseconds)
                        return SoftTimeout();
                    var row = new string[fieldReferences.Count];
                    for (int index = 0; index < row.Length; index++)
                    {
                        object raw = fieldReferences[index].Value;
                        row[index] = raw == null || raw == DBNull.Value
                            ? null : Convert.ToString(raw, CultureInfo.InvariantCulture);
                        if (row[index] != null &&
                            row[index].Length > ReportQueryLimits.MaximumCellCharacters)
                            return HostResult<ReportQueryPage>.Failure(new HostError(
                                HostErrorCode.ResultTooLarge, "The report contains an oversized value.",
                                "REPORT_QUERY_CELL_LIMIT"));
                    }
                    rows.Add(row);
                    if (rows.Count > ReportQueryLimits.MaximumRows)
                        return HostResult<ReportQueryPage>.Failure(new HostError(
                            HostErrorCode.ResultTooLarge, "The report has more than 500 rows. Add filters.",
                            "REPORT_QUERY_ROW_LIMIT"));
                    recordset.MoveNext();
                }
                timer.Stop();
                return ReportQueryLimits.SelectPage(compiled.Value, rows, page, pageSize,
                    timer.ElapsedMilliseconds);
            }
            catch (Exception exception)
            {
                return HostResult<ReportQueryPage>.Failure(MapException(exception, "SDK_REPORT_QUERY"));
            }
            finally
            {
                foreach (SAPbobsCOM.Field field in fieldReferences) ReleaseRcw(field);
                ReleaseRcw(fields);
                ReleaseRcw(recordset);
            }
        }

        private static HostResult<ReportQueryPage> SoftTimeout() =>
            HostResult<ReportQueryPage>.Failure(new HostError(
                HostErrorCode.Timeout, "The report query exceeded the accepted soft deadline.",
                "REPORT_QUERY_SOFT_TIMEOUT"));
    }
}
