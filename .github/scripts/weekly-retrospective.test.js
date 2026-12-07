'use strict';

const assert = require('node:assert/strict');
const fs = require('node:fs');
const test = require('node:test');
const {
  assessAdmission,
  ensureCurrentCycle,
  isoWeek,
  isValidIsoCycle,
  parseInventory,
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
      '## Evidence checklist',
      '- [x] Review all open and closed issues for the completed cycle.',
      '- [x] Review merged and closed-unmerged pull requests for the cycle.',
      '- [x] Search all open and closed issues before creating action issues.',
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
    user: { login: 'github-actions[bot]' },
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

test('validates the ISO week range for its year', () => {
  assert.equal(isValidIsoCycle('2025-W52'), true);
  assert.equal(isValidIsoCycle('2025-W53'), false);
  assert.equal(isValidIsoCycle('2026-W53'), true);
  for (const cycle of ['2026-W00', '2026-W54', '2026-W99', '2026-53']) {
    assert.equal(isValidIsoCycle(cycle), false, cycle);
  }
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

test('the CLI inventory requires complete paginated metadata', () => {
  const inventory = {
    schema: 'github-issue-inventory:v1',
    source: 'github-api-paginated',
    repository: 'Jamula/Andreja',
    fetchedAt: NOW,
    paginationComplete: true,
    truncated: false,
    issues: [completedIssue(), actionIssue()],
  };
  assert.deepEqual(parseInventory(inventory), inventory);
  assert.throws(() => parseInventory([]), /verified paginated GitHub API metadata/);
  assert.throws(
    () => parseInventory({ ...inventory, truncated: true }),
    /verified paginated GitHub API metadata/
  );
  assert.throws(
    () => parseInventory({ ...inventory, paginationComplete: false }),
    /verified paginated GitHub API metadata/
  );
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

test('admission ignores syntactically valid but untrusted public issue text', () => {
  const untrusted = completedIssue({
    number: 705,
    user: { login: 'external-user' },
  });
  assert.equal(
    validateCompletedIssue(untrusted, [untrusted, actionIssue()]).reason,
    'provenance-unverified'
  );
  assert.equal(assessAdmission({
    now: NOW,
    issues: [untrusted, actionIssue()],
    inventoryComplete: true,
  }).reason, 'retrospective-overdue');
});

test('explicit maintainer acceptance provides alternate verified provenance', () => {
  const accepted = completedIssue({
    number: 706,
    user: { login: 'external-user' },
    labels: [{ name: 'feedback' }, { name: 'retrospective:accepted' }],
  });
  assert.equal(validateCompletedIssue(accepted, [accepted, actionIssue()]).valid, true);

  const maintainerCreated = completedIssue({
    number: 709,
    user: { login: 'maintainer' },
    author_association: 'MEMBER',
  });
  assert.equal(
    validateCompletedIssue(maintainerCreated, [maintainerCreated, actionIssue()]).valid,
    true
  );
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

test('invalid and future cycle identifiers fail closed', () => {
  for (const cycle of ['2026-W00', '2026-W99', '2025-W53']) {
    const invalid = completedIssue({ cycle });
    assert.equal(
      validateCompletedIssue(invalid, [invalid, actionIssue()]).reason,
      'cycle-invalid',
      cycle
    );
  }

  const futureCycle = completedIssue({ cycle: '2099-W01' });
  assert.equal(assessAdmission({
    now: NOW,
    issues: [futureCycle, actionIssue()],
    inventoryComplete: true,
  }).reason, 'future-cycle-record');

  const openFutureCycle = {
    ...futureCycle,
    number: 710,
    state: 'open',
  };
  assert.equal(assessAdmission({
    now: NOW,
    issues: [completedIssue(), openFutureCycle, actionIssue()],
    inventoryComplete: true,
  }).reason, 'future-cycle-record');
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

test('completed records require every mandatory evidence item to be checked', () => {
  const issue = completedIssue();
  const unchecked = completedIssue({
    body: issue.body.replace(
      '- [x] Review all open and closed issues for the completed cycle.',
      '- [ ] Review all open and closed issues for the completed cycle.'
    ),
  });
  assert.equal(
    validateCompletedIssue(unchecked, [unchecked, actionIssue()]).reason,
    'evidence-checklist-incomplete'
  );

  const missing = completedIssue({
    body: issue.body.replace(
      '- [x] Review merged and closed-unmerged pull requests for the cycle.\n',
      ''
    ),
  });
  assert.equal(
    validateCompletedIssue(missing, [missing, actionIssue()]).reason,
    'evidence-checklist-incomplete'
  );

  const duplicated = completedIssue({
    body: issue.body.replace(
      '- [x] Search all open and closed issues before creating action issues.',
      '- [ ] Search all open and closed issues before creating action issues.\n'
        + '- [x] Search all open and closed issues before creating action issues.'
    ),
  });
  assert.equal(
    validateCompletedIssue(duplicated, [duplicated, actionIssue()]).reason,
    'evidence-checklist-incomplete'
  );
});

test('cycle creation is idempotent and never invents a second record', () => {
  assert.equal(
    ensureCurrentCycle({ now: NOW, issues: [], inventoryComplete: true }).action,
    'create'
  );
  const pending = {
    number: 702,
    title: '[Weekly retrospective]: 2026-W50',
    body: '<!-- weekly-retrospective:v2 -->',
    state: 'open',
    user: { login: 'github-actions[bot]' },
  };
  assert.deepEqual(ensureCurrentCycle({
    now: NOW,
    issues: [pending],
    inventoryComplete: true,
  }), {
    action: 'reuse',
    cycle: '2026-W50',
    issueNumber: 702,
  });
  assert.deepEqual(ensureCurrentCycle({
    now: NOW,
    issues: [pending, { ...pending, number: 703 }],
    inventoryComplete: true,
  }), {
    action: 'error',
    reason: 'duplicate-cycle-records',
    cycle: '2026-W50',
    issueNumbers: [702, 703],
  });
});

test('cycle reuse requires complete inventory and verified provenance', () => {
  const untrusted = {
    number: 707,
    title: '[Weekly retrospective]: 2026-W50',
    body: '<!-- weekly-retrospective:v2 -->',
    state: 'open',
    user: { login: 'external-user' },
  };
  assert.equal(ensureCurrentCycle({
    now: NOW,
    issues: [untrusted],
    inventoryComplete: true,
  }).action, 'create');
  assert.deepEqual(ensureCurrentCycle({
    now: NOW,
    issues: [],
    inventoryComplete: false,
  }), {
    action: 'error',
    reason: 'issue-inventory-incomplete',
  });

  const accepted = {
    ...untrusted,
    number: 708,
    labels: [{ name: 'retrospective:accepted' }],
  };
  assert.deepEqual(ensureCurrentCycle({
    now: NOW,
    issues: [accepted],
    inventoryComplete: true,
  }), {
    action: 'reuse',
    cycle: '2026-W50',
    issueNumber: 708,
  });
});

test('a generated cycle issue validates after the documented completion steps', () => {
  const plan = ensureCurrentCycle({
    now: NOW,
    issues: [],
    inventoryComplete: true,
  });
  const completedBody = plan.body
    .replace('- Status: pending', '- Status: complete')
    .replace('- Completed at: ', '- Completed at: 2026-12-06T06:30:00Z')
    .replace(
      '- Evidence window: ',
      '- Evidence window: 2026-11-29T06:30:00Z through 2026-12-06T06:30:00Z'
    )
    .replace('- Shipped count: ', '- Shipped count: 8')
    .replace('- Open count: ', '- Open count: 42')
    .replaceAll('- [ ] Review ', '- [x] Review ')
    .replaceAll('- [ ] Search ', '- [x] Search ');
  const completed = {
    number: 704,
    title: plan.title,
    state: 'closed',
    body: completedBody,
    labels: [{ name: 'feedback' }],
    user: { login: 'github-actions[bot]' },
  };

  assert.deepEqual(validateCompletedIssue(completed, [completed]), {
    valid: true,
    completedAt: new Date('2026-12-06T06:30:00Z'),
    cycle: '2026-W50',
  });
});

test('test runs use a concurrency group separate from the scheduled writer', () => {
  const workflow = fs.readFileSync(
    '.github/workflows/weekly-retrospective.yml',
    'utf8'
  );
  assert.match(
    workflow,
    /group: weekly-retrospective-\$\{\{ \(github\.event_name == 'schedule' \|\| github\.event_name == 'workflow_dispatch'\) && 'writer' \|\| github\.run_id \}\}/
  );
  assert.match(workflow, /cancel-in-progress: false/);
});
