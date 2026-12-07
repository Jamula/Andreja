'use strict';

const assert = require('node:assert/strict');
const test = require('node:test');
const {
  assessAdmission,
  ensureCurrentCycle,
  isoWeek,
  validateCompletedIssue,
} = require('./weekly-retrospective.js');

const NOW = '2026-12-07T07:00:00Z';

function completedIssue(overrides = {}) {
  const cycle = overrides.cycle || '2026-W48';
  return {
    number: 700,
    title: `[Weekly retrospective]: ${cycle}`,
    state: 'closed',
    body: [
      '<!-- weekly-retrospective:v2 -->',
      `# Weekly retrospective - ${cycle}`,
      '',
      `- Cycle: ${cycle}`,
      '- Status: complete',
      '- Completed at: 2026-12-01T06:30:00Z',
      '- Evidence window: 2026-11-24T06:30:00Z through 2026-12-01T06:30:00Z',
      '- Shipped count: 8',
      '- Open count: 42',
      '',
      '## Blockers',
      '- No blockers.',
      '',
      '## Decisions',
      '- Keep the repository path fail closed. -- Reference: #297',
      '',
      '## Action issues',
      '- #297: Restore the canonical retrospective path',
      '',
    ].join('\n'),
    labels: [{ name: 'feedback' }],
    ...overrides,
  };
}

function actionIssue(overrides = {}) {
  return {
    number: 297,
    state: 'open',
    title: 'Retrospective action',
    body: '',
    labels: [{ name: 'retro-action' }],
    ...overrides,
  };
}

test('calculates ISO week across calendar-year boundaries', () => {
  assert.equal(isoWeek('2025-12-29T12:00:00Z'), '2026-W01');
  assert.equal(isoWeek('2026-12-07T07:00:00Z'), '2026-W50');
});

test('an incomplete issue inventory fails closed', () => {
  assert.deepEqual(assessAdmission({
    now: NOW,
    issues: [],
    inventoryComplete: 'true',
  }), {
    allowed: false,
    reason: 'issue-inventory-incomplete',
  });
});

test('a missing or stale completion requires a retrospective', () => {
  assert.equal(assessAdmission({
    now: NOW,
    issues: [],
    inventoryComplete: true,
  }).reason, 'retrospective-overdue');

  const stale = completedIssue({
    body: completedIssue().body
      .replace(
        '- Completed at: 2026-12-01T06:30:00Z',
        '- Completed at: 2026-11-30T05:59:59Z'
      )
      .replace(
        '2026-11-24T06:30:00Z through 2026-12-01T06:30:00Z',
        '2026-11-23T05:59:59Z through 2026-11-30T05:59:58Z'
      ),
  });
  assert.equal(assessAdmission({
    now: NOW,
    issues: [stale, actionIssue()],
    inventoryComplete: true,
  }).reason, 'retrospective-overdue');
});

test('a valid completion permits admission through the seven-day boundary', () => {
  const issue = completedIssue();
  assert.equal(validateCompletedIssue(issue, [issue, actionIssue()]).valid, true);
  assert.equal(assessAdmission({
    now: '2026-12-08T06:30:00Z',
    issues: [issue, actionIssue()],
    inventoryComplete: true,
  }).reason, 'retrospective-current');
  assert.equal(assessAdmission({
    now: '2026-12-08T06:30:00.001Z',
    issues: [issue, actionIssue()],
    inventoryComplete: true,
  }).reason, 'retrospective-overdue');
});

test('an open current record does not invalidate the prior completed cycle', () => {
  const pending = {
    number: 701,
    title: '[Weekly retrospective]: 2026-W50',
    state: 'open',
    body: '<!-- weekly-retrospective:v2 -->\n- Cycle: 2026-W50\n- Status: pending',
    labels: [{ name: 'feedback' }],
  };
  assert.equal(assessAdmission({
    now: NOW,
    issues: [completedIssue(), pending, actionIssue()],
    inventoryComplete: true,
  }).reason, 'retrospective-current');
});

test('closed malformed or future records fail closed', () => {
  const malformed = completedIssue({
    body: completedIssue().body.replace('Status: complete', 'Status: pending'),
  });
  assert.equal(assessAdmission({
    now: NOW,
    issues: [malformed, actionIssue()],
    inventoryComplete: true,
  }).detail, 'completion-status-missing');

  const future = completedIssue({
    body: completedIssue().body.replaceAll(
      '2026-12-01T06:30:00Z',
      '2026-12-08T06:30:00Z'
    ),
  });
  assert.equal(assessAdmission({
    now: NOW,
    issues: [future, actionIssue()],
    inventoryComplete: true,
  }).reason, 'future-completion-record');
});

test('duplicate canonical cycle records fail closed', () => {
  const duplicate = completedIssue({ number: 701 });
  assert.deepEqual(assessAdmission({
    now: NOW,
    issues: [completedIssue(), duplicate, actionIssue()],
    inventoryComplete: true,
  }), {
    allowed: false,
    reason: 'duplicate-cycle-records',
    cycle: '2026-W48',
    issueNumbers: [700, 701],
  });
});

test('completed action references require existing retro-action issues', () => {
  const issue = completedIssue();
  assert.equal(
    validateCompletedIssue(issue, [issue, actionIssue({ labels: [] })]).reason,
    'action-issue-invalid'
  );
  assert.equal(
    validateCompletedIssue(issue, [issue]).reason,
    'action-issue-invalid'
  );
});

test('cycle creation is idempotent and never invents a second record', () => {
  assert.equal(
    ensureCurrentCycle({ now: NOW, issues: [] }).action,
    'create'
  );
  const pending = {
    number: 702,
    title: '[Weekly retrospective]: 2026-W50',
    body: '<!-- weekly-retrospective:v2 -->',
    state: 'open',
  };
  assert.deepEqual(ensureCurrentCycle({ now: NOW, issues: [pending] }), {
    action: 'reuse',
    cycle: '2026-W50',
    issueNumber: 702,
  });
  assert.deepEqual(ensureCurrentCycle({
    now: NOW,
    issues: [pending, { ...pending, number: 703 }],
  }), {
    action: 'error',
    reason: 'duplicate-cycle-records',
    cycle: '2026-W50',
    issueNumbers: [702, 703],
  });
});

test('a generated cycle issue validates after the documented completion steps', () => {
  const plan = ensureCurrentCycle({ now: NOW, issues: [] });
  const completedBody = plan.body
    .replace('- Status: pending', '- Status: complete')
    .replace('- Completed at: ', '- Completed at: 2026-12-06T06:30:00Z')
    .replace(
      '- Evidence window: ',
      '- Evidence window: 2026-11-29T06:30:00Z through 2026-12-06T06:30:00Z'
    )
    .replace('- Shipped count: ', '- Shipped count: 8')
    .replace('- Open count: ', '- Open count: 42');
  const completed = {
    number: 704,
    title: plan.title,
    state: 'closed',
    body: completedBody,
    labels: [{ name: 'feedback' }],
  };

  assert.deepEqual(validateCompletedIssue(completed, [completed]), {
    valid: true,
    completedAt: new Date('2026-12-06T06:30:00Z'),
    cycle: '2026-W50',
  });
});
