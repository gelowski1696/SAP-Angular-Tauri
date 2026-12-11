import { describe, expect, it } from 'vitest';
import { parsePosOrderJson } from './pos-order-import';

const sample = {
  OrderNo: 42,
  StoreCode: 'WH01',
  SrcType: 'C001',
  CustAddress: 'Test address',
  Note: 'POS test',
  TranDate: '2027-01-15',
  PostDate: '2027-01-14',
  Items: [{ RowNum: 0, ItemCode: 'I001', ItemQty: 2, ItemAmt: 12.5 }],
};

describe('POS order import', () => {
  it('maps the B1IF sample fields to a DI API sales order draft', () => {
    expect(parsePosOrderJson(JSON.stringify(sample))).toEqual({
      cardCode: 'C001',
      dueDate: '2027-01-15',
      postingDate: '2027-01-14',
      externalReference: 'WH01-42',
      shippingAddress: 'Test address',
      comments: 'POS test',
      lines: [{ itemCode: 'I001', quantity: 2, priceAfterVat: 12.5, warehouseCode: 'WH01' }],
    });
  });

  it('rejects ambiguous batches and invalid line amounts before SAP calls', () => {
    expect(() => parsePosOrderJson(JSON.stringify([sample, sample]))).toThrow('one POS order');
    expect(() =>
      parsePosOrderJson(
        JSON.stringify({
          ...sample,
          Items: [{ ...sample.Items[0], ItemAmt: -1 }],
        }),
      ),
    ).toThrow('nonnegative');
  });
});
