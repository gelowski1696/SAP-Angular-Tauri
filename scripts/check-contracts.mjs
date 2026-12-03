import { readFileSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const scriptDirectory = dirname(fileURLToPath(import.meta.url));
const repositoryRoot = resolve(scriptDirectory, "..");
const read = (path) => readFileSync(resolve(repositoryRoot, path), "utf8");
const contract = JSON.parse(read("contracts/tauri-commands.json"));
const angularContracts = read("apps/desktop/src/app/core/models/contracts.ts");
const angularErrors = read("apps/desktop/src/app/core/errors/app-error.ts");
const angularService = read(
  "apps/desktop/src/app/core/services/sap-client.service.ts",
);
const angularLookup = read(
  "apps/desktop/src/app/features/item-lookup/item-lookup.component.ts",
);
const rustDomain = read("apps/desktop/src-tauri/src/domain/mod.rs");
const rustErrors = read("apps/desktop/src-tauri/src/errors/mod.rs");
const rustLib = read("apps/desktop/src-tauri/src/lib.rs");
const rustServices = read("apps/desktop/src-tauri/src/services/mod.rs");

function fail(message) {
  throw new Error(`Contract consistency failure: ${message}`);
}

function unique(values, label) {
  if (new Set(values).size !== values.length)
    fail(`${label} contains duplicates`);
  return values;
}

function sameSet(actual, expected, label) {
  const left = [...unique(actual, label)].sort();
  const right = [...unique(expected, "canonical contract")].sort();
  if (JSON.stringify(left) !== JSON.stringify(right)) {
    fail(
      `${label} differs: actual=${JSON.stringify(left)} expected=${JSON.stringify(right)}`,
    );
  }
}

function block(source, pattern, label) {
  const match = source.match(pattern);
  if (!match) fail(`could not parse ${label}`);
  return match[1];
}

function tsFields(typeName) {
  const body = block(
    angularContracts,
    new RegExp(`export interface ${typeName} \\{([\\s\\S]*?)\\n\\}`),
    `TypeScript interface ${typeName}`,
  );
  return Object.fromEntries(
    [...body.matchAll(/^\s*(\w+)\??:\s*([^;]+);/gm)].map((match) => [
      match[1],
      match[2].replace(/\s+/g, " ").trim(),
    ]),
  );
}

function snakeToCamel(value) {
  return value.replace(/_([a-z])/g, (_, letter) => letter.toUpperCase());
}

function rustFields(typeName) {
  const declarationPattern = new RegExp(
    `#\\[derive\\([^\\]]*(?:Serialize|Deserialize)[^\\]]*\\)\\]\\s*` +
      `#\\[serde\\(rename_all = "camelCase"\\)\\]` +
      `(?:\\s*#\\[serde\\(deny_unknown_fields\\)\\])?\\s*pub struct ${typeName} \\{`,
  );
  if (!declarationPattern.test(rustDomain)) {
    fail(
      `Rust struct ${typeName} must derive Serde and serialize with camelCase fields`,
    );
  }
  const body = block(
    rustDomain,
    new RegExp(`pub struct ${typeName} \\{([\\s\\S]*?)\\n\\}`),
    `Rust struct ${typeName}`,
  );
  return Object.fromEntries(
    [...body.matchAll(/^\s*pub\s+(\w+):\s*([^,\n]+),/gm)].map((match) => [
      snakeToCamel(match[1]),
      match[2].replace(/\s+/g, " ").trim(),
    ]),
  );
}

const canonicalCommands = contract.commands.map((command) => command.name);
const angularCommandBlock = block(
  angularService,
  /export const TAURI_COMMANDS = \{([\s\S]*?)\} as const;/,
  "Angular command map",
);
const angularCommands = [...angularCommandBlock.matchAll(/:\s*'([^']+)'/g)].map(
  (match) => match[1],
);
const rustCommandBlock = block(
  rustDomain,
  /pub const COMMAND_NAMES: \[&str; \d+\] = \[([\s\S]*?)\];/,
  "Rust command list",
);
const rustCommands = [...rustCommandBlock.matchAll(/"([^"]+)"/g)].map(
  (match) => match[1],
);
const handlerBlock = block(
  rustLib,
  /generate_handler!\[([\s\S]*?)\]\)/,
  "Tauri handler registration",
);
const registeredCommands = [...handlerBlock.matchAll(/commands::(\w+)/g)].map(
  (match) => match[1],
);
sameSet(angularCommands, canonicalCommands, "Angular command map");
sameSet(rustCommands, canonicalCommands, "Rust command list");
sameSet(registeredCommands, canonicalCommands, "Tauri handler registration");

for (const [typescriptName, specification] of Object.entries(contract.types)) {
  const actualTs = tsFields(typescriptName);
  const actualRust = rustFields(specification.rustName);
  const expectedNames = Object.keys(specification.fields);
  sameSet(
    Object.keys(actualTs),
    expectedNames,
    `TypeScript ${typescriptName} fields`,
  );
  sameSet(
    Object.keys(actualRust),
    expectedNames,
    `Rust ${specification.rustName} fields`,
  );
  for (const [field, expected] of Object.entries(specification.fields)) {
    if (actualTs[field] !== expected.typescript) {
      fail(
        `TypeScript ${typescriptName}.${field} is ${actualTs[field]}, expected ${expected.typescript}`,
      );
    }
    if (actualRust[field] !== expected.rust) {
      fail(
        `Rust ${specification.rustName}.${field} is ${actualRust[field]}, expected ${expected.rust}`,
      );
    }
  }
}

const itemCommand = contract.commands.find(
  (command) => command.name === "get_item_by_code",
);
if (!itemCommand?.request) fail("get_item_by_code request metadata is missing");
if (
  !angularService.includes(
    "const request: ItemLookupRequest = { itemCode };",
  ) ||
  !angularService.includes("{ request }")
) {
  fail("Angular get_item_by_code invoke argument shape differs");
}
if (!rustDomain.includes("#[serde(deny_unknown_fields)]")) {
  fail("Rust ItemLookupRequest must deny unknown fields");
}
if (!rustDomain.includes("pub struct ItemLookupRequest")) {
  fail("Rust ItemLookupRequest is missing");
}

const canonicalErrorCodes = contract.error.codes.map((entry) => entry.value);
const tsErrorBlock = block(
  angularContracts,
  /export type AppErrorCode =([\s\S]*?);/,
  "TypeScript AppErrorCode",
);
const tsErrorCodes = [...tsErrorBlock.matchAll(/'([^']+)'/g)].map(
  (match) => match[1],
);
const knownCodeBlock = block(
  angularErrors,
  /const knownCodes = new Set<AppErrorCode>\(\[([\s\S]*?)\]\);/,
  "frontend known error codes",
);
const knownCodes = [...knownCodeBlock.matchAll(/'([^']+)'/g)].map(
  (match) => match[1],
);
const rustErrorCodes = [...new Set([...rustErrors.matchAll(/code:\s*"([A-Z_]+)"/g)].map(
  (match) => match[1],
))];
sameSet(tsErrorCodes, canonicalErrorCodes, "TypeScript error union");
sameSet(knownCodes, canonicalErrorCodes, "frontend known error codes");
sameSet(
  rustErrorCodes,
  contract.error.codes
    .filter((entry) => entry.source === "rust")
    .map((entry) => entry.value),
  "Rust error codes",
);

const runtimeValues = contract.runtimeMode.values;
const tsRuntime = block(
  angularContracts,
  /export type RuntimeMode = ([^;]+);/,
  "TypeScript RuntimeMode",
);
sameSet(
  [...tsRuntime.matchAll(/'([^']+)'/g)].map((match) => match[1]),
  runtimeValues,
  "TypeScript runtime modes",
);
const rustGateway = read("apps/desktop/src-tauri/src/sap/live.rs");
for (const runtimeValue of runtimeValues) {
  if (!rustGateway.includes(`"${runtimeValue}"`)) {
    fail(`Rust gateway does not recognize ${runtimeValue} mode`);
  }
}
if (!rustLib.includes('gateway: Arc::new(LiveSapGateway::new())')) {
  fail("Rust application must initialize only the live gateway");
}

const maximum = contract.limits.itemCodeMaxCharacters;
if (!angularLookup.includes(`const MAX_ITEM_CODE_LENGTH = ${maximum};`)) {
  fail("Angular item-code maximum differs");
}
if (
  !rustServices.includes(`pub const MAX_ITEM_CODE_LENGTH: usize = ${maximum};`)
) {
  fail("Rust item-code maximum differs");
}
if (!angularLookup.includes("[...String(control.value ?? '')].length")) {
  fail("Angular must count Unicode scalar values for item-code length");
}
if (!rustServices.includes("normalized.chars().count()")) {
  fail("Rust must count Unicode scalar values for item-code length");
}

console.log(
  `Contract consistency: PASS (${canonicalCommands.length} commands, ${Object.keys(contract.types).length} types, ${canonicalErrorCodes.length} error codes)`,
);
