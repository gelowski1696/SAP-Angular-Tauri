import { SalesOrderDraft } from '../../core/models/contracts';

type RecordValue = Record<string, unknown>;

function record(value: unknown): RecordValue {
  if (!value || typeof value !== 'object' || Array.isArray(value)) {
    throw new Error('Expected one POS order object.');
  }
  return value as RecordValue;
}

function text(value: unknown, name: string, max: number): string {
  if (
    typeof value !== 'string' ||
    !value.trim() ||
    value.length > max ||
    /[\u0000-\u001f]/.test(value)
  ) {
    throw new Error(`${name} is missing or invalid.`);
  }
  return value.trim();
}

function date(value: unknown, name: string): string {
  const result = text(value, name, 10);
  const parsed = new Date(`${result}T00:00:00Z`);
  if (
    !/^\d{4}-\d{2}-\d{2}$/.test(result) ||
    Number.isNaN(parsed.getTime()) ||
    parsed.toISOString().slice(0, 10) !== result
  ) {
    throw new Error(`${name} must use YYYY-MM-DD.`);
  }
  return result;
}

function number(value: unknown, name: string, allowZero: boolean): number {
  if (
    typeof value !== 'number' ||
    !Number.isFinite(value) ||
    (allowZero ? value < 0 : value <= 0)
  ) {
    throw new Error(`${name} must be a ${allowZero ? 'nonnegative' : 'positive'} number.`);
  }
  return value;
}

export function parsePosOrderJson(json: string): SalesOrderDraft {
  if (new TextEncoder().encode(json).length > 60_000) {
    throw new Error('The POS order exceeds the 60 KB import limit.');
  }
  let parsed: unknown;
  try {
    parsed = JSON.parse(json);
  } catch {
    throw new Error('Enter valid POS order JSON.');
  }
  if (Array.isArray(parsed)) {
    if (parsed.length !== 1) throw new Error('Import one POS order at a time.');
    parsed = parsed[0];
  }
  const source = record(parsed);
  const storeCode = text(source['StoreCode'], 'StoreCode', 8);
  const rawOrderNo = source['OrderNo'];
  const orderNo =
    typeof rawOrderNo === 'number' && Number.isSafeInteger(rawOrderNo)
      ? String(rawOrderNo)
      : text(rawOrderNo, 'OrderNo', 30);
  if (!/^\d+$/.test(orderNo) || orderNo.length > 30) {
    throw new Error('OrderNo must contain digits only.');
  }
  const possibleLines = Object.values(source).filter(
    (value) =>
      Array.isArray(value) &&
      value.length > 0 &&
      typeof value[0] === 'object' &&
      value[0] !== null &&
      'ItemCode' in value[0],
  );
  if (possibleLines.length !== 1) throw new Error('Expected one POS item array.');
  const rows = possibleLines[0] as unknown[];
  if (rows.length > 100) throw new Error('An order may contain at most 100 lines.');
  return {
    cardCode: text(source['SrcType'], 'SrcType (SAP customer code)', 15),
    dueDate: date(source['TranDate'], 'TranDate'),
    postingDate: date(source['PostDate'], 'PostDate'),
    externalReference: `${storeCode}-${orderNo}`,
    shippingAddress:
      source['CustAddress'] == null ? undefined : text(source['CustAddress'], 'CustAddress', 254),
    comments: source['Note'] == null ? undefined : text(source['Note'], 'Note', 254),
    lines: rows.map((value, index) => {
      const row = record(value);
      return {
        itemCode: text(row['ItemCode'], `Line ${index + 1} ItemCode`, 50),
        quantity: number(row['ItemQty'], `Line ${index + 1} ItemQty`, false),
        priceAfterVat: number(row['ItemAmt'], `Line ${index + 1} ItemAmt`, true),
        warehouseCode: storeCode,
      };
    }),
  };
}
