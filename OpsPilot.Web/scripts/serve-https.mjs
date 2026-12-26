import { execFileSync, spawnSync } from 'node:child_process';
import { mkdtempSync, rmSync, rmdirSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

const check = spawnSync('dotnet', ['dev-certs', 'https', '--check', '--trust'], { stdio: 'inherit' });
if (check.status !== 0) {
  console.error('Install the .NET SDK and run dotnet dev-certs https --trust before starting OpsPilot.');
  process.exit(1);
}

// Angular requires separate PEM files. Export into a per-run, private directory outside the web root.
const dir = mkdtempSync(join(tmpdir(), 'opspilot-https-'));
const cert = join(dir, 'localhost.pem');
const key = join(dir, 'localhost.key');
try {
  if (process.platform === 'win32') {
    const sid = execFileSync('powershell.exe', ['-NoProfile', '-Command',
      '[Security.Principal.WindowsIdentity]::GetCurrent().User.Value'], { encoding: 'utf8' }).trim();
    if (!/^S-1-[0-9-]+$/.test(sid)) throw new Error('Cannot identify the certificate owner.');
    execFileSync('icacls.exe', [dir, '/inheritance:r', '/grant:r', '*' + sid + ':(OI)(CI)F']);
  }
  execFileSync('dotnet', ['dev-certs', 'https', '--export-path', cert, '--format', 'PEM', '--no-password'],
    { stdio: 'inherit' });
  const result = spawnSync(process.execPath, [
    'node_modules/@angular/cli/bin/ng.js', 'serve', '--host', 'localhost', '--port', '4200',
    '--ssl', '--ssl-cert', cert, '--ssl-key', key,
  ], { stdio: 'inherit' });
  if (result.error) throw result.error;
  process.exitCode = result.status ?? 1;
} finally {
  rmSync(key, { force: true });
  rmSync(cert, { force: true });
  rmdirSync(dir);
}
