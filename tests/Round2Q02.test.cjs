const { test } = require('node:test');
const assert = require('node:assert/strict');
const { spawnSync } = require('node:child_process');
const path = require('node:path');
test('Q02 validates real release anchors, visible identities and scoped digests offline', () => {
  const fixture = path.join(__dirname, 'round2-q02-fixtures.ps1');
  const args = ['-NoLogo', '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', fixture];
  let result = spawnSync('pwsh', args, { encoding:'utf8', windowsHide:true, timeout:90000 });
  if (result.error?.code === 'ENOENT') result = spawnSync('powershell.exe', args, { encoding:'utf8', windowsHide:true, timeout:90000 });
  assert.ifError(result.error);
  assert.equal(result.status, 0, result.stdout + '\n' + result.stderr);
  assert.match(result.stdout, /Q02 fixtures total=42 shell=/);
});
