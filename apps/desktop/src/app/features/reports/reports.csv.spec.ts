import { describe, expect, it } from 'vitest';
import { ItemRecord } from '../../core/models/contracts';
import { buildReportCsv } from './reports.csv';

describe('report CSV', () => {
  it('uses the selected order and protects spreadsheet consumers', () => {
    const row = {
      itemCode: '=HYPERLINK("https://example.test")',
      itemName: 'Part, "A"',
      itemGroup: '1',
      inventoryUom: 'EA',
      active: true,
      inventoryItem: true,
      salesItem: false,
      purchaseItem: false,
    } as ItemRecord;
    const csv = buildReportCsv(['itemName', 'itemCode', 'active'], [row], (field) => field);
    expect(csv).toBe(
      '\uFEFF"itemName","itemCode","active"\r\n"Part, ""A""","\'=HYPERLINK(""https://example.test"")","Yes"\r\n',
    );
  });

  it('escapes formulas after invisible prefix characters', () => {
    const row = { itemCode: '\u200B=1+1' } as ItemRecord;
    expect(buildReportCsv(['itemCode'], [row], () => 'Code')).toContain('"\'\u200B=1+1"');
  });
});
