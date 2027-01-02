import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { oneLine, openHighRisks, parseAcceptedAlerts, parseIgnoredRules } from './high-risk-gate.mjs';

const read = name => readFileSync(new URL(name, import.meta.url), 'utf8');
const accepted = parseAcceptedAlerts(read('./accepted-alerts.tsv'));
const ignored = parseIgnoredRules(read('./rules.tsv'));

const UNITS = { uri: 'http://localhost:5199/api/units', method: 'POST', param: 'code', attack: 'units', evidence: '' };
const WAREHOUSES = {
  uri: 'http://localhost:5199/api/warehouses',
  method: 'POST',
  param: 'code',
  attack: 'warehouses',
  evidence: ''
};

function report(instances, alert = {}) {
  const count = String(instances.length);
  const base = { pluginid: '6', name: 'Path Traversal', riskcode: '3', count, systemic: false };
  return { site: [{ alerts: [{ ...base, instances, ...alert }] }] };
}
const open = data => openHighRisks(data, ignored, accepted);

test('the two known false positives pass', () => {
  assert.deepEqual(open(report([UNITS, WAREHOUSES])), []);
});

for (const [what, change] of [
  ['a real traversal attack on the same field', { attack: '../../../../etc/passwd' }],
  ['the same attack on another address', { uri: 'http://localhost:5199/api/attachments' }],
  ['a longer address', { uri: 'http://localhost:5199/api/units/1' }],
  ['an address with a detour', { uri: 'http://localhost:5199/api/attachments/../units' }],
  ['an address with a fragment', { uri: 'http://localhost:5199/api/units#/../x' }],
  ['another host', { uri: 'http://evil.example/api/units' }],
  ['evidence of a leaked file', { evidence: 'root:x:0:0' }],
  ['no evidence field at all', { evidence: undefined }],
  ['another field', { param: 'name' }],
  ['another method', { method: 'PUT' }]
]) {
  test(`${what} fails, also next to an accepted alert`, () => {
    const found = open(report([WAREHOUSES, { ...UNITS, ...change }]));
    assert.equal(found.length, 1);
    assert.equal(found[0].rule, '6');
  });
}

test('the same address and attack under another rule fails', () => {
  assert.equal(open(report([UNITS], { pluginid: '40018' })).length, 1);
});

test('instances the report left out cannot be checked, so they fail', () => {
  assert.equal(open(report([UNITS], { count: '7' })).length, 1);
  assert.equal(open(report([UNITS], { systemic: true })).length, 1);
  assert.equal(open(report([], { count: '0' })).length, 1);
});

test('text of the report cannot write a runner command into the log', () => {
  for (const text of ['N\n::error::pwn', 'x ##[error]pwn', 'a\r::stop-commands::t']) {
    const line = oneLine(text);
    assert.doesNotMatch(line, /[\r\n]|##\[|::/);
  }
  assert.equal(oneLine('Path Traversal'), 'Path Traversal');
});

test('only high risk counts, and a rule switched off in rules.tsv does not', () => {
  const other = { ...UNITS, attack: 'x' };
  assert.equal(open(report([other], { riskcode: '2' })).length, 0);
  assert.equal(open(report([other], { pluginid: [...ignored][0] })).length, 0);
});

test('a line without all six columns is refused: it must not accept more than it says', () => {
  assert.throws(() => parseAcceptedAlerts('6\tPOST\t/api/units\tcode\t\treason'), /line 1/);
  assert.throws(() => parseAcceptedAlerts('6\tPOST\t/api/units\tcode\tunits'), /line 1/);
});

test('a report without sites is refused: nothing was scanned', () => {
  assert.throws(() => open({}), /no site/);
  assert.throws(() => open({ site: [] }), /no site/);
});
