// Fails the weekly ZAP scan on a high-risk alert that nobody has accepted (.github/workflows/dast.yml, docs/security/dast.md).
//   node .github/zap/high-risk-gate.mjs zap-wrk/report.json
// Accepted: a rule switched off for the whole API (IGNORE in rules.tsv), or one exact alert (accepted-alerts.tsv).
import { readFileSync, realpathSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const HIGH = '3';
const ACCEPTED_COLUMNS = 6;
/** The API under scan (DAST_PORT in dast.yml). */
const SCANNED_API = 'http://localhost:5199';

function rows(text) {
  return text
    .split(/\r?\n/)
    .map((line, index) => ({ number: index + 1, line }))
    .filter(({ line }) => line.trim() !== '' && !line.startsWith('#'))
    .map(({ number, line }) => ({ number, cells: line.split('\t').map(cell => cell.trim()) }));
}

/** The rule ids set to IGNORE in rules.tsv. */
export function parseIgnoredRules(text) {
  return new Set(rows(text).filter(row => row.cells[1] === 'IGNORE').map(row => row.cells[0]));
}

/** The exact alerts of accepted-alerts.tsv. Throws on a line with a missing column: it would accept more than it says. */
export function parseAcceptedAlerts(text) {
  return rows(text).map(({ number, cells }) => {
    if (cells.length !== ACCEPTED_COLUMNS || cells.includes('')) {
      throw new Error(`accepted-alerts.tsv line ${number}: expected ${ACCEPTED_COLUMNS} filled columns`);
    }
    const [rule, method, path, param, attack] = cells;
    return { rule, method, path, param, attack };
  });
}

/** ZAP may list only some instances of an alert; the ones it left out cannot be checked, so such an alert is never accepted. */
function isComplete(alert) {
  const listed = alert.instances?.length ?? 0;
  return listed > 0 && Number(alert.count) === listed && alert.systemic !== true;
}

/** The address is compared as text: a parsed one would hide a detour (`/x/../units`). Evidence means ZAP saw something leak. */
function isAccepted(alert, instance, accepted) {
  return accepted.some(
    entry =>
      entry.rule === alert.pluginid &&
      entry.method === instance.method &&
      instance.uri === SCANNED_API + entry.path &&
      entry.param === instance.param &&
      entry.attack === instance.attack &&
      instance.evidence === ''
  );
}

/** The high-risk alerts nobody accepted, each with the instances that are still open. */
export function openHighRisks(report, ignoredRules, accepted) {
  if (!report.site?.length) {
    throw new Error('The report has no site: nothing was scanned.');
  }
  return report.site
    .flatMap(site => site.alerts ?? [])
    .filter(alert => alert.riskcode === HIGH && !ignoredRules.has(alert.pluginid))
    .map(alert => ({
      rule: alert.pluginid,
      name: alert.name,
      isComplete: isComplete(alert),
      instances: (alert.instances ?? []).filter(instance => !isAccepted(alert, instance, accepted))
    }))
    .filter(alert => !alert.isComplete || alert.instances.length > 0);
}

/** Report text for the job log: on one line, and without the marks the runner reads as a command (`::x::`, `##[x]`). */
export function oneLine(text) {
  return String(text)
    .replace(/[\r\n]+/g, ' ')
    .replace(/::/g, ': :')
    .replace(/##\[/g, '## [');
}

function main(reportPath) {
  const read = name => readFileSync(new URL(name, import.meta.url), 'utf8');
  const report = JSON.parse(readFileSync(reportPath, 'utf8'));
  const open = openHighRisks(
    report,
    parseIgnoredRules(read('./rules.tsv')),
    parseAcceptedAlerts(read('./accepted-alerts.tsv'))
  );
  for (const alert of open) {
    console.log(`HIGH  ${oneLine(alert.rule)}  ${oneLine(alert.name)}  (${alert.instances.length} instance(s) not accepted)`);
    for (const { method, uri, param, attack, evidence } of alert.instances) {
      console.log(`      ${oneLine(JSON.stringify({ method, uri, param, attack, evidence }))}`);
    }
    if (!alert.isComplete) {
      console.log('      The report does not list every instance, so none of them can be accepted.');
    }
  }
  console.log('---- alerts by risk (all rules) ----');
  const byRisk = new Map();
  for (const { riskdesc } of report.site.flatMap(site => site.alerts ?? [])) {
    byRisk.set(riskdesc, (byRisk.get(riskdesc) ?? 0) + 1);
  }
  for (const [risk, count] of byRisk) {
    console.log(`${oneLine(risk)}: ${count}`);
  }
  if (open.length > 0) {
    console.log('High-risk alerts found. See the report artifact and docs/security/dast.md.');
    process.exitCode = 1;
  }
}

// Real paths: through a symlink the two would differ, and the gate would pass without having looked.
if (process.argv[1] && realpathSync(process.argv[1]) === realpathSync(fileURLToPath(import.meta.url))) {
  main(process.argv[2]);
}
