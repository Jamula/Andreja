'use strict';

const fs = require('node:fs');
const path = require('node:path');

const DEFAULT_TEAM_PATH = path.join('.squad', 'team.md');
const FALLBACK_ROLE_PATTERN = /(?:^|\W)(?:lead|architect)(?:\W|$)/i;

function tableCells(line) {
  const cells = line.trim().split('|');
  if (cells[0] === '') cells.shift();
  if (cells.at(-1) === '') cells.pop();
  return cells.map(cell => cell.trim());
}

function parseRoster(markdown) {
  const lines = markdown.replace(/\r\n/g, '\n').split('\n');
  const membersHeading = lines.findIndex(line => /^##\s+Members\s*$/i.test(line.trim()));
  if (membersHeading < 0) return [];

  const nextSectionOffset = lines
    .slice(membersHeading + 1)
    .findIndex(line => /^##\s+\S/.test(line.trim()));
  const membersEnd = nextSectionOffset < 0
    ? lines.length
    : membersHeading + 1 + nextSectionOffset;
  const headerIndex = lines.findIndex(
    (line, index) =>
      index > membersHeading &&
      index < membersEnd &&
      tableCells(line).some(cell => cell.toLowerCase() === 'name') &&
      tableCells(line).some(cell => cell.toLowerCase() === 'role')
  );
  if (headerIndex < 0) return [];

  const header = tableCells(lines[headerIndex]).map(cell => cell.toLowerCase());
  const nameIndex = header.indexOf('name');
  const roleIndex = header.indexOf('role');
  const statusIndex = header.indexOf('status');
  const separator = tableCells(lines[headerIndex + 1] || '');
  if (nameIndex < 0 || roleIndex < 0 || separator.length !== header.length) return [];

  const roster = [];
  for (let index = headerIndex + 2; index < lines.length; index++) {
    const line = lines[index];
    if (!line.trim().startsWith('|')) break;
    const cells = tableCells(line);
    const name = cells[nameIndex] || '';
    const role = cells[roleIndex] || '';
    if (!name || !role) continue;
    roster.push({
      name,
      role,
      status: statusIndex >= 0 ? (cells[statusIndex] || '') : '',
    });
  }
  return roster;
}

function checkReadiness(team) {
  const roster = parseRoster(team);
  const hasFallback = roster.some(
    ({ role, status }) =>
      status.toLowerCase() === 'active' && FALLBACK_ROLE_PATTERN.test(role)
  );
  if (!hasFallback) {
    throw new Error(
      'Squad triage is not ready: .squad/team.md needs a configured active member with a Lead or Architect role. Complete the approved roster before retrying.'
    );
  }
  return roster;
}

function checkTeamFile(teamPath = DEFAULT_TEAM_PATH) {
  let team;
  try {
    team = fs.readFileSync(teamPath, 'utf8');
  } catch (error) {
    throw new Error(`Squad triage is not ready: cannot read ${teamPath}: ${error.message}`);
  }
  return checkReadiness(team);
}

if (require.main === module) {
  try {
    checkTeamFile(process.argv[2] || DEFAULT_TEAM_PATH);
    console.log('Squad roster has an active triage fallback.');
  } catch (error) {
    console.error(error.message);
    process.exitCode = 1;
  }
}

module.exports = { checkReadiness, checkTeamFile, parseRoster };
