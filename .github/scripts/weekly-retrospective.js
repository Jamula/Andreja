'use strict';

const fs = require('node:fs');

const WINDOW_MILLISECONDS = 7 * 24 * 60 * 60 * 1000;
const SCHEMA_MARKER = '<!-- weekly-retrospective:v2 -->';
const NO_BLOCKERS = 'No blockers.';
const NO_DECISIONS = 'No new decision required.';
const NO_ACTIONS = 'No action issues after complete duplicate search.';
const ACCEPTED_PROVENANCE_LABEL = 'retrospective:accepted';
const WORKFLOW_ACTOR = 'github-actions[bot]';
const INVENTORY_SCHEMA = 'github-issue-inventory:v1';
const INVENTORY_SOURCE = 'github-api-paginated';
const EVIDENCE_CHECKLIST_ITEMS = [
  'Review all open and closed issues for the completed cycle.',
  'Review merged and closed-unmerged pull requests for the cycle.',
  'Search all open and closed issues before creating action issues.',
];
const RFC3339_TIMESTAMP =
  /^(\d{4})-(\d{2})-(\d{2})T([01]\d|2[0-3]):([0-5]\d):([0-5]\d)(?:\.(\d{1,3}))?(Z|[+-](?:(?:0\d|1[0-3]):[0-5]\d|14:00))$/;
const CANONICAL_TITLE = /^\[Weekly retrospective\]: (\d{4})-W(\d{2})$/;
const BLOCKER_REFERENCE =
  /^(?:#\d+|[^/\s]+\/[^/#\s]+#\d+|https:\/\/github\.com\/[^/\s]+\/[^/\s]+\/(?:issues|pull)\/\d+)$/;

function requiredDate(value, name) {
  const match = typeof value === 'string' ? value.match(RFC3339_TIMESTAMP) : null;
  if (!match) {
    throw new Error(`${name} must be a timezone-qualified RFC 3339 timestamp`);
  }

  const year = Number(match[1]);
  const month = Number(match[2]);
  const day = Number(match[3]);
  const leapYear = year % 4 === 0 && (year % 100 !== 0 || year % 400 === 0);
  const daysInMonth = [
    31, leapYear ? 29 : 28, 31, 30, 31, 30,
    31, 31, 30, 31, 30, 31,
  ];
  if (month < 1 || month > 12 || day < 1 || day > daysInMonth[month - 1]) {
    throw new Error(`${name} must be a timezone-qualified RFC 3339 timestamp`);
  }

  const timestamp = Date.parse(value);
  if (!Number.isFinite(timestamp)) {
    throw new Error(`${name} must be a timezone-qualified RFC 3339 timestamp`);
  }
  return new Date(timestamp);
}

function isoWeek(dateValue) {
  const date = dateValue instanceof Date
    ? new Date(dateValue.getTime())
    : requiredDate(dateValue, 'date');
  if (!Number.isFinite(date.getTime())) {
    throw new Error('date must be a valid Date or RFC 3339 timestamp');
  }

  date.setUTCHours(0, 0, 0, 0);
  const day = date.getUTCDay() || 7;
  date.setUTCDate(date.getUTCDate() + 4 - day);
  const yearStart = new Date(Date.UTC(date.getUTCFullYear(), 0, 1));
  const week = Math.ceil((((date - yearStart) / 86400000) + 1) / 7);
  return `${date.getUTCFullYear()}-W${String(week).padStart(2, '0')}`;
}

function isoWeeksInYear(year) {
  return Number(isoWeek(`${year}-12-28T00:00:00Z`).split('-W')[1]);
}

function isValidIsoCycle(cycle) {
  const match = String(cycle || '').match(/^(\d{4})-W(\d{2})$/);
  if (!match) return false;
  const year = Number(match[1]);
  const week = Number(match[2]);
  return week >= 1 && week <= isoWeeksInYear(year);
}

function cycleTitle(cycle) {
  return `[Weekly retrospective]: ${cycle}`;
}

function field(content, name) {
  const escaped = name.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  const match = content.match(new RegExp(`^- ${escaped}:\\s*(.*)$`, 'im'));
  return match ? match[1].trim() : null;
}

function sectionEntries(content, name) {
  const lines = content.split(/\r?\n/);
  const start = lines.findIndex((line) => line.trim() === `## ${name}`);
  if (start < 0) return null;

  const end = lines.findIndex(
    (line, index) => index > start && /^##\s+\S/.test(line.trim())
  );
  const body = lines
    .slice(start + 1, end < 0 ? lines.length : end)
    .map((line) => line.trim())
    .filter(Boolean);
  if (body.length === 0 || body.some((line) => !/^- \S/.test(line))) return null;
  return body.map((line) => line.slice(2));
}

function labelNames(issue) {
  return (issue.labels || [])
    .map((label) => String(typeof label === 'string' ? label : label.name).toLowerCase());
}

function isCanonicalShape(issue) {
  const title = String(issue.title || '');
  const body = String(issue.body || '');
  return body.includes(SCHEMA_MARKER) || CANONICAL_TITLE.test(title);
}

function hasVerifiedProvenance(issue) {
  const creator = String(issue.user?.login || '').toLowerCase();
  const association = String(issue.author_association || issue.authorAssociation || '')
    .toUpperCase();
  return creator === WORKFLOW_ACTOR
    || labelNames(issue).includes(ACCEPTED_PROVENANCE_LABEL)
    || ['OWNER', 'MEMBER', 'COLLABORATOR'].includes(association);
}

function isCanonicalCandidate(issue) {
  return isCanonicalShape(issue) && hasVerifiedProvenance(issue);
}

function candidateCycle(issue) {
  const match = String(issue.title || '').match(CANONICAL_TITLE);
  return match ? `${match[1]}-W${match[2]}` : null;
}

function parseEvidenceWindow(value) {
  const match = typeof value === 'string' ? value.match(/^(.+) through (.+)$/) : null;
  if (!match) throw new Error('evidence window must contain two timestamps');
  const start = requiredDate(match[1], 'evidence window start');
  const end = requiredDate(match[2], 'evidence window end');
  if (start >= end) throw new Error('evidence window start must precede its end');
  return { start, end };
}

function issueByNumber(issues, number) {
  return issues.find((issue) => Number(issue.number) === number);
}

function validateSections(body, issues) {
  const blockers = sectionEntries(body, 'Blockers');
  const decisions = sectionEntries(body, 'Decisions');
  const actions = sectionEntries(body, 'Action issues');
  if (!blockers || !decisions || !actions) {
    return { valid: false, reason: 'required-sections-invalid' };
  }

  if (!(blockers.length === 1 && blockers[0] === NO_BLOCKERS)
    && !blockers.every((entry) => BLOCKER_REFERENCE.test(entry))) {
    return { valid: false, reason: 'blockers-invalid' };
  }

  if (!(decisions.length === 1 && decisions[0] === NO_DECISIONS)
    && !decisions.every((entry) => /^.+ -- Reference: .+$/.test(entry))) {
    return { valid: false, reason: 'decisions-invalid' };
  }

  if (actions.length === 1 && actions[0] === NO_ACTIONS) {
    return { valid: true };
  }

  const invalidAction = actions.find((entry) => {
    const match = entry.match(/^#(\d+): .+$/);
    if (!match) return true;
    const actionIssue = issueByNumber(issues, Number(match[1]));
    return !actionIssue || !labelNames(actionIssue).includes('retro-action');
  });
  return invalidAction
    ? { valid: false, reason: 'action-issue-invalid' }
    : { valid: true };
}

function validateEvidenceChecklist(body) {
  const lines = body.split(/\r?\n/);
  const start = lines.findIndex((line) => line.trim() === '## Evidence checklist');
  if (start < 0) return { valid: false, reason: 'evidence-checklist-missing' };

  const end = lines.findIndex(
    (line, index) => index > start && /^##\s+\S/.test(line.trim())
  );
  const entries = lines.slice(start + 1, end < 0 ? lines.length : end);
  const incomplete = EVIDENCE_CHECKLIST_ITEMS.find((item) => {
    const expectedText = item.toLowerCase();
    const matches = entries.filter((line) => {
      const match = line.trim().match(/^- \[([ x])\] (.+)$/i);
      return match && match[2].toLowerCase() === expectedText;
    });
    return matches.length !== 1
      || !/^-\s+\[x\]\s/i.test(matches[0].trim());
  });
  return incomplete
    ? { valid: false, reason: 'evidence-checklist-incomplete' }
    : { valid: true };
}

function validateCompletedIssue(issue, issues = []) {
  if (!issue || !isCanonicalShape(issue)) {
    return { valid: false, reason: 'not-a-canonical-record' };
  }
  if (!hasVerifiedProvenance(issue)) {
    return { valid: false, reason: 'provenance-unverified' };
  }

  const titleCycle = candidateCycle(issue);
  const body = String(issue.body || '');
  if (!body.includes(SCHEMA_MARKER)) {
    return { valid: false, reason: 'schema-marker-missing' };
  }
  if (!titleCycle) return { valid: false, reason: 'title-invalid' };
  if (!isValidIsoCycle(titleCycle)) {
    return { valid: false, reason: 'cycle-invalid' };
  }
  if (String(issue.state || '').toLowerCase() !== 'closed') {
    return { valid: false, reason: 'record-not-closed' };
  }
  if (field(body, 'Cycle') !== titleCycle) {
    return { valid: false, reason: 'cycle-mismatch' };
  }
  if (field(body, 'Status')?.toLowerCase() !== 'complete') {
    return { valid: false, reason: 'completion-status-missing' };
  }

  let completedAt;
  let evidenceWindow;
  try {
    completedAt = requiredDate(field(body, 'Completed at'), 'Completed at');
    evidenceWindow = parseEvidenceWindow(field(body, 'Evidence window'));
  } catch {
    return { valid: false, reason: 'record-timestamps-invalid' };
  }
  if (evidenceWindow.end > completedAt) {
    return { valid: false, reason: 'evidence-window-invalid' };
  }
  if (!/^\d+$/.test(field(body, 'Shipped count') || '')
    || !/^\d+$/.test(field(body, 'Open count') || '')) {
    return { valid: false, reason: 'counts-invalid' };
  }

  const checklist = validateEvidenceChecklist(body);
  if (!checklist.valid) return checklist;

  const sections = validateSections(body, issues);
  return sections.valid
    ? { valid: true, completedAt, cycle: titleCycle }
    : sections;
}

function assessAdmission({ now, issues = [], inventoryComplete = false }) {
  const current = requiredDate(now, 'now');
  if (inventoryComplete !== true) {
    return { allowed: false, reason: 'issue-inventory-incomplete' };
  }

  const candidates = issues.filter(isCanonicalCandidate);
  const futureCycleCandidate = candidates.find((issue) => {
    const cycle = candidateCycle(issue);
    return cycle && isValidIsoCycle(cycle) && cycle > isoWeek(current);
  });
  if (futureCycleCandidate) {
    return {
      allowed: false,
      reason: 'future-cycle-record',
      issueNumber: futureCycleCandidate.number,
      cycle: candidateCycle(futureCycleCandidate),
    };
  }
  const cycles = new Map();
  for (const issue of candidates) {
    const cycle = candidateCycle(issue) || '<invalid>';
    cycles.set(cycle, [...(cycles.get(cycle) || []), issue]);
  }
  const duplicate = [...cycles.entries()].find(([, records]) => records.length > 1);
  if (duplicate) {
    return {
      allowed: false,
      reason: 'duplicate-cycle-records',
      cycle: duplicate[0],
      issueNumbers: duplicate[1].map((issue) => issue.number),
    };
  }

  const closed = candidates.filter(
    (issue) => String(issue.state || '').toLowerCase() === 'closed'
  );
  const invalid = closed
    .map((issue) => ({ issue, validation: validateCompletedIssue(issue, issues) }))
    .find(({ validation }) => !validation.valid);
  if (invalid) {
    return {
      allowed: false,
      reason: 'invalid-completion-record',
      issueNumber: invalid.issue.number,
      detail: invalid.validation.reason,
    };
  }

  const completed = closed
    .map((issue) => ({ issue, validation: validateCompletedIssue(issue, issues) }))
    .filter(({ validation }) => validation.valid)
    .sort((left, right) =>
      right.validation.completedAt.getTime() - left.validation.completedAt.getTime());
  const future = completed.find(({ validation }) => validation.completedAt > current);
  if (future) {
    return {
      allowed: false,
      reason: 'future-completion-record',
      issueNumber: future.issue.number,
    };
  }

  const latest = completed[0];
  if (latest
    && current.getTime() - latest.validation.completedAt.getTime() <= WINDOW_MILLISECONDS) {
    return {
      allowed: true,
      reason: 'retrospective-current',
      issueNumber: latest.issue.number,
    };
  }
  return { allowed: false, reason: 'retrospective-overdue' };
}

function pendingIssueBody(cycle) {
  if (!isValidIsoCycle(cycle)) throw new Error('cycle must be a valid ISO week');
  return [
    SCHEMA_MARKER,
    `# Weekly retrospective - ${cycle}`,
    '',
    `- Cycle: ${cycle}`,
    '- Status: pending',
    '- Completed at: ',
    '- Evidence window: ',
    '- Shipped count: ',
    '- Open count: ',
    '',
    '## Evidence checklist',
    '- [ ] Review all open and closed issues for the completed cycle.',
    '- [ ] Review merged and closed-unmerged pull requests for the cycle.',
    '- [ ] Search all open and closed issues before creating action issues.',
    '',
    '## Completion instructions',
    'Before closing this issue, replace pending fields with RFC 3339 UTC values,',
    'set the status to complete, and ensure every concrete action references a',
    'GitHub issue labeled `retro-action` or a duplicate already owning that work.',
    '',
    '## Blockers',
    `- ${NO_BLOCKERS}`,
    '',
    '## Decisions',
    `- ${NO_DECISIONS}`,
    '',
    '## Action issues',
    `- ${NO_ACTIONS}`,
    '',
  ].join('\n');
}

function ensureCurrentCycle({ now, issues = [], inventoryComplete = false }) {
  if (inventoryComplete !== true) {
    return { action: 'error', reason: 'issue-inventory-incomplete' };
  }
  const current = requiredDate(now, 'now');
  const cycle = isoWeek(current);
  const matching = issues.filter(
    (issue) => isCanonicalCandidate(issue) && candidateCycle(issue) === cycle
  );
  if (matching.length > 1) {
    return {
      action: 'error',
      reason: 'duplicate-cycle-records',
      cycle,
      issueNumbers: matching.map((issue) => issue.number),
    };
  }
  if (matching.length === 1) {
    return { action: 'reuse', cycle, issueNumber: matching[0].number };
  }
  return {
    action: 'create',
    cycle,
    title: cycleTitle(cycle),
    body: pendingIssueBody(cycle),
  };
}

function parseInventory(value) {
  if (!value
    || value.schema !== INVENTORY_SCHEMA
    || value.source !== INVENTORY_SOURCE
    || value.paginationComplete !== true
    || value.truncated !== false
    || typeof value.repository !== 'string'
    || !/^[^/\s]+\/[^/\s]+$/.test(value.repository)
    || !Array.isArray(value.issues)) {
    throw new Error('issue inventory must carry verified paginated GitHub API metadata');
  }
  requiredDate(value.fetchedAt, 'inventory fetchedAt');
  return value;
}

function readInventory(file) {
  return parseInventory(JSON.parse(fs.readFileSync(file, 'utf8')));
}

if (require.main === module) {
  const mode = process.argv[2];
  const inputIndex = process.argv.indexOf('--input');
  const nowIndex = process.argv.indexOf('--now');
  if (!['audit', 'ensure'].includes(mode) || inputIndex < 0 || nowIndex < 0) {
    console.error(
      'Usage: node weekly-retrospective.js <audit|ensure> --input <issues.json> --now <RFC3339>'
    );
    process.exitCode = 2;
  } else {
    try {
      const inventory = readInventory(process.argv[inputIndex + 1]);
      const options = {
        now: process.argv[nowIndex + 1],
        issues: inventory.issues,
        inventoryComplete: true,
      };
      const result = mode === 'ensure'
        ? ensureCurrentCycle(options)
        : assessAdmission(options);
      console.log(JSON.stringify(result, null, 2));
      if ((mode === 'audit' && !result.allowed) || result.action === 'error') {
        process.exitCode = 1;
      }
    } catch (error) {
      console.error(error.message);
      process.exitCode = 1;
    }
  }
}

module.exports = {
  SCHEMA_MARKER,
  assessAdmission,
  ensureCurrentCycle,
  isoWeek,
  isValidIsoCycle,
  parseInventory,
  pendingIssueBody,
  validateCompletedIssue,
};
