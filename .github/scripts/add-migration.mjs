// What add-migration.yml made, read from the working tree after `dotnet ef migrations add`: node add-migration.mjs
// collect --name <Name> --out <dir>.
//
// Stages the three migrations projects' Migrations folders and compares them with HEAD. When every project's new migration
// has an empty Up and Down, the model has no change: it says so and makes nothing to commit (changed=false), unless
// ALLOW_EMPTY is "true" (the migration is wanted for SQL to be written into it). Otherwise it
// copies the added and modified files to <dir>/files/<path> and lists the deleted ones in <dir>/deleted.txt (for the commit
// job, which uploads and reads nothing else), and writes the files and each project's Up body to the run's summary.
// Exit 0 done, 1 a project got no new migration (or an unexpected change), 2 usage.
import { execFileSync } from 'node:child_process';
import { appendFileSync, copyFileSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { blanked } from './check-migrations.mjs';

export const PROVIDERS = ['SqlServer', 'Postgres', 'Sqlite'];
export const migrationsDir = provider => `GrifballWebApp.Migrations.${provider}/Migrations`;
const SUMMARY_LIMIT = 20000; // characters of one Up body in the summary (GitHub caps a step's summary at 1 MiB)

/** The text between the braces of `protected override void <method>(MigrationBuilder migrationBuilder)`, or null. Found in
 * the code with its comments and literals blanked (the tokenizer of check-migrations.mjs), so a brace in a string can't end it. */
export function methodBody(source, method) {
  const code = blanked(source);
  const head = new RegExp(`void\\s+${method}\\s*\\(\\s*MigrationBuilder\\s+\\w+\\s*\\)\\s*\\{`).exec(code);
  if (!head) return null;
  let depth = 1;
  const start = head.index + head[0].length;
  for (let i = start; i < code.length; i++) {
    depth += code[i] === '{' ? 1 : 0;
    depth -= code[i] === '}' ? 1 : 0;
    if (depth === 0) return source.slice(start, i);
  }
  return null;
}

/** True when a method body has no code: only whitespace and comments. */
export const isEmpty = body => body !== null && blanked(body).trim() === '';

/** A message for a `::error::` annotation: its newlines would end the annotation. */
export const escapeAnnotation = text => String(text).replaceAll('%', '%25').replaceAll('\r', '%0D').replaceAll('\n', '%0A');

/** `git diff --cached --name-status` lines as {status, path}. */
export function parseStatus(text) {
  return text.split('\n').filter(Boolean).map(line => {
    const [status, ...paths] = line.split('\t');
    return { status: status[0], path: paths[paths.length - 1] };
  });
}

/** The new migration's file in each project (an added .cs that is neither a Designer nor the snapshot), or an error. */
export function newMigrations(changes) {
  return PROVIDERS.map(provider => {
    const dir = `${migrationsDir(provider)}/`;
    const added = changes.filter(c => c.status === 'A' && c.path.startsWith(dir) && c.path.endsWith('.cs')
      && !c.path.endsWith('.Designer.cs') && !c.path.endsWith('ModelSnapshot.cs') && !c.path.slice(dir.length).includes('/'));
    if (added.length !== 1) throw new Error(`${provider}: expected one new migration, found ${added.length}`);
    return { provider, path: added[0].path };
  });
}

const clip = text => (text.length > SUMMARY_LIMIT ? `${text.slice(0, SUMMARY_LIMIT)}\n// ... (${text.length - SUMMARY_LIMIT} more characters)` : text);

/** The run summary: the files and each project's Up body. */
export function summary({ name, files, deleted, ups }) {
  const lines = [`## Migration ${name}`, '', 'Files to commit:', ''];
  for (const f of files) lines.push(`- \`${f}\``);
  if (deleted.length) lines.push('', 'Files removed (the branch\'s earlier migration):', '', ...deleted.map(f => `- \`${f}\``));
  for (const { provider, up } of ups) lines.push('', `### ${provider}: Up`, '', '```csharp', clip(up.trim() || '// (empty)'), '```');
  return `${lines.join('\n')}\n`;
}

function main(argv) {
  const opt = n => { const i = argv.indexOf(`--${n}`); return i < 0 ? undefined : argv[i + 1]; };
  const name = opt('name');
  const out = opt('out');
  if (argv[0] !== 'collect' || !name || !out) { console.error('usage: add-migration.mjs collect --name <Name> --out <dir>'); return 2; }
  const git = (...args) => execFileSync('git', args, { // NOSONAR(S4036): the runner's own git, found as its shell finds it
    encoding: 'utf8', maxBuffer: 1 << 28 });
  const dirs = PROVIDERS.map(migrationsDir);
  git('add', '-A', '--', ...dirs);
  const changes = parseStatus(git('diff', '--cached', '--no-renames', '--name-status', 'HEAD', '--', ...dirs));
  const outside = changes.filter(c => !'AMD'.includes(c.status));
  if (outside.length) { console.error(`::error::${escapeAnnotation(`unexpected change: ${outside.map(c => `${c.status} ${c.path}`).join(", ")}`)}`); return 1; }
  let migrations;
  try { migrations = newMigrations(changes); } catch (error) { console.error(`::error title=No migration made::${escapeAnnotation(error.message)}`); return 1; }

  const ups = migrations.map(({ provider, path }) => {
    const source = readFileSync(path, 'utf8');
    const up = methodBody(source, 'Up');
    const down = methodBody(source, 'Down');
    if (up === null || down === null) throw new Error(`${path}: no Up or Down method found`);
    return { provider, up, empty: isEmpty(up) && isEmpty(down) };
  });
  const write = (file, text) => { if (process.env[file]) appendFileSync(process.env[file], text); };

  if (ups.every(u => u.empty) && process.env.ALLOW_EMPTY !== 'true') {
    const fix = process.env.STALE_FIX;
    const stale = fix ? `\n**The branch's snapshots are stale.** They differ from master's although the branch has no migration of its own, so this run only used master's copies and the branch keeps its own. Put them back with:\n\n\`\`\`sh\n${fix}\n\`\`\`\n\nThen commit and push.\n` : '';
    if (fix) console.log(`::warning title=Stale snapshots on the branch::Nothing was committed, but the branch's snapshots are stale: ${escapeAnnotation(fix)}`);
    const text = `## Migration ${name}\n\nThe model has no change since master: the migration's Up and Down are empty in all three projects, so nothing was committed. If the branch's own migration was meant to be replaced, it was left as it is.\n${stale}`;
    console.log(text);
    write('GITHUB_STEP_SUMMARY', text);
    write('GITHUB_OUTPUT', 'changed=false\n');
    return 0;
  }

  const files = changes.filter(c => c.status !== 'D').map(c => c.path);
  const deleted = changes.filter(c => c.status === 'D').map(c => c.path);
  for (const f of files) { mkdirSync(join(out, 'files', dirname(f)), { recursive: true }); copyFileSync(f, join(out, 'files', f)); }
  writeFileSync(join(out, 'deleted.txt'), deleted.map(f => `${f}\n`).join(''));
  const text = summary({ name, files, deleted, ups });
  console.log(text);
  write('GITHUB_STEP_SUMMARY', text);
  write('GITHUB_OUTPUT', 'changed=true\n');
  return 0;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  try { process.exitCode = main(process.argv.slice(2)); } catch (error) { console.error(`::error::${escapeAnnotation(error.message)}`); process.exitCode = 1; }
}
