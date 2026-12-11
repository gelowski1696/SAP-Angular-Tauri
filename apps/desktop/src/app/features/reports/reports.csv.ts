import { ItemRecord, ItemReportField } from '../../core/models/contracts';

function cell(value: unknown): string {
  let text =
    value == null ? '' : typeof value === 'boolean' ? (value ? 'Yes' : 'No') : String(value);
  if (/^[\p{C}\p{Z}]*[=+\-@]/u.test(text)) text = `'${text}`;
  return `"${text.replace(/"/g, '""')}"`;
}

export function buildReportCsv(
  columns: ItemReportField[],
  rows: ItemRecord[],
  label: (field: ItemReportField) => string,
): string {
  const lines = [columns.map((field) => cell(label(field))).join(',')];
  for (const row of rows) lines.push(columns.map((field) => cell(row[field])).join(','));
  return `\uFEFF${lines.join('\r\n')}\r\n`;
}
