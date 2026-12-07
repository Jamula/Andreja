'use strict';

const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const test = require('node:test');
const {
  checkReadiness,
  checkTeamFile,
  parseRoster,
} = require('./squad-readiness.js');

const team = (role, status = 'active') => `## Members
| Name | Role | Status |
|---|---|---|
| Seven | ${role} | ${status} |
`;

test('parses the configured member roster', () => {
  assert.deepEqual(parseRoster(team('Platform Lead')), [
    { name: 'Seven', role: 'Platform Lead', status: 'active' },
  ]);
});

test('requires an active Lead or Architect roster member', () => {
  for (const roster of [
    '',
    team('Coordinator'),
    team('Leadership'),
    team('Lead', 'inactive'),
    team('Architect', 'paused'),
    `## Members
| Name | Role |
|---|---|
| Seven | Lead |
`,
  ]) {
    assert.throws(
      () => checkReadiness(roster),
      /configured active member with a Lead or Architect role/
    );
  }

  assert.doesNotThrow(() => checkReadiness(team('Platform Lead')));
  assert.doesNotThrow(() => checkReadiness(team('Security Architect')));
});

test('does not use a table outside the Members section', () => {
  const roster = `## Members

## Historical roster
| Name | Role | Status |
|---|---|---|
| Seven | Lead | active |
`;
  assert.throws(
    () => checkReadiness(roster),
    /configured active member with a Lead or Architect role/
  );
});

test('matches role tokens without accepting substrings', () => {
  assert.doesNotThrow(() => checkReadiness(team('Delivery Lead (fallback)')));
  assert.throws(() => checkReadiness(team('Leadership')), /configured active member/);
  assert.throws(() => checkReadiness(team('Architecting')), /configured active member/);
});

test('reads the checked-in approved roster', () => {
  const roster = checkTeamFile();
  assert.ok(roster.some(({ role, status }) =>
    status.toLowerCase() === 'active' && /\blead\b/i.test(role)));
});

test('reports a missing roster as not ready', () => {
  const missing = path.join(os.tmpdir(), `missing-${process.pid}-${Date.now()}.md`);
  assert.throws(
    () => checkTeamFile(missing),
    /Squad triage is not ready: cannot read/
  );
});

test('heartbeat runs readiness before any other job work', () => {
  const workflow = fs
    .readFileSync('.github/workflows/squad-heartbeat.yml', 'utf8')
    .replace(/\r\n/g, '\n');
  const readiness = workflow.indexOf('node .github/scripts/squad-readiness.js');
  const tests = workflow.indexOf('node --test .github/scripts/squad-readiness.test.js');
  assert.ok(readiness >= 0, 'heartbeat readiness command is missing');
  assert.ok(tests > readiness, 'heartbeat must validate readiness before tests');
  assert.doesNotMatch(workflow, /contents:\s*write/);
});
