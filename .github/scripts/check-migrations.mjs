#!/usr/bin/env node
// Checks that new EF Core migrations were made by `dotnet ef migrations add`, not written by hand:
//   - each has its <id>.Designer.cs, with the [Migration("<id>")] attribute and BuildTargetModel (the target model);
//   - its id is a yyyyMMddHHmmss UTC timestamp no later than the commit that added the file (plus an hour of clock skew);
//   - it sorts after every migration that already existed, and new ones sort in the order they were committed.
// Migrations that existed before are left alone: they are applied already and their ids can't change. One that is gone
// fails, unless the history rewrite (--renames <file>: a C# file whose lines pair "<old id>" with "<new id>") renames it
// to a migration that is there; that one is checked as a new one.
//
//   node check-migrations.mjs --dir <migrations folder> --base <ref>   CI: migrations added since the merge base of <ref>
//                                                                      and HEAD, timed by the commits that added them
//                                                                      (no such <ref>, as a push's all-zero "before":
//                                                                      the commit before HEAD)
//   node check-migrations.mjs --dir <migrations folder> --staged       pre-commit hook: migrations added in the index,
//                                                                      timed now
// --renames <file> is read as committed (--base) or staged (--staged). Run it from inside the repository. It needs only
// node and git; copied from NoahSurprenant/pspsps. Tests: node --test .github/scripts/tests/check-migrations.test.mjs
// (the Migrations workflow runs them).
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const leewaySeconds = 3600;
const fileName = /^(\d+_\w+)\.cs$/;
const designerName = /^(\d+_\w+)\.Designer\.cs$/;

/** The UTC time (seconds) an id's yyyyMMddHHmmss prefix stands for, or null when it isn't a valid one. */
export function idTime(migration) {
  const m = /^(\d{4})(\d{2})(\d{2})(\d{2})(\d{2})(\d{2})(?:_|$)/.exec(migration);
  if (!m) {
    return null;
  }
  const [year, month, day, hour, minute, second] = m.slice(1).map(Number);
  const date = new Date(Date.UTC(year, month - 1, day, hour, minute, second));
  const valid = date.getUTCFullYear() === year && date.getUTCMonth() === month - 1 && date.getUTCDate() === day
    && date.getUTCHours() === hour && date.getUTCMinutes() === minute && date.getUTCSeconds() === second;
  return valid ? date.getTime() / 1000 : null;
}

const iso = (seconds) => new Date(seconds * 1000).toISOString().replace('.000Z', 'Z');
const regenerate = 'delete it and make it again with `dotnet ef migrations add`';

// C# comments and literals, in the order they start: a // inside a string is not a comment, and quotes in a comment are not a string.
const tokens = /@"(?:[^"]|"")*"|"(?:[^"\\\n]|\\.)*"|'(?:[^'\\\n]|\\.)*'|\/\/[^\n]*|\/\*[\s\S]*?\*\//g;
const isComment = (token) => token.startsWith('//') || token.startsWith('/*');

/** C# source with its comments blanked, and with string and char literals blanked too unless `keepStrings`; same length. */
export function blanked(source, keepStrings = false) {
  return source.replace(tokens, (token) => {
    if (isComment(token)) {
      return token.replace(/[^\n]/g, ' ');
    }
    if (keepStrings) {
      return token;
    }
    const open = token.startsWith('@') ? 2 : 1;
    return token.slice(0, open) + ' '.repeat(token.length - open - 1) + token.slice(-1);
  });
}

/** The body of the method whose signature matches (in code with comments and literals blanked), or null. */
function methodBody(code, signature) {
  const m = signature.exec(code);
  if (!m) {
    return null;
  }
  let depth = 1;
  for (let i = m.index + m[0].length; i < code.length; i++) {
    depth += code[i] === '{' ? 1 : 0;
    depth -= code[i] === '}' ? 1 : 0;
    if (depth === 0) {
      return code.slice(m.index + m[0].length, i);
    }
  }
  return null;
}

const buildTargetModel = /protected\s+override\s+void\s+BuildTargetModel\s*\(\s*ModelBuilder\s+modelBuilder\s*\)\s*\{/;

/**
 * Why a Designer file isn't one the tool wrote, or null when it is: it needs the [Migration("<id>")] attribute and a
 * BuildTargetModel(ModelBuilder modelBuilder) override that builds something, in code (not in comments or strings).
 */
export function designerProblem({ migration, designer }) {
  if (designer === null) {
    return `${migration} has no ${migration}.Designer.cs: it was not made by \`dotnet ef migrations add\`; ${regenerate}`;
  }
  const code = blanked(designer);
  const ids = [...code.matchAll(/\[\s*Migration\s*\(\s*"\s*"\s*\)\s*\]/g)]
    .map((m) => designer.slice(m.index, m.index + m[0].length))
    .map((attribute) => /"(.*)"/.exec(attribute)[1]);
  if (!ids.includes(migration)) {
    return `${migration}.Designer.cs lacks [Migration("${migration}")], so it was not made by the tool; ${regenerate}`;
  }
  const body = methodBody(code, buildTargetModel);
  if (body === null || !/\bmodelBuilder\s*\.|\.\s*Entity\s*\(/.test(body)) {
    return `${migration}.Designer.cs has no BuildTargetModel that builds the target model, so it was not made by the tool; ${regenerate}`;
  }
  return null;
}

/** Old id to new id, from a C# file whose lines pair two quoted migration ids (comments are skipped). */
export function parseRenames(source) {
  const renames = new Map();
  for (const line of blanked(source, true).split('\n')) {
    const ids = [...line.matchAll(/"(\d{14}_\w+)"/g)].map((m) => m[1]);
    if (ids.length === 2) {
      renames.set(ids[0], ids[1]);
    }
  }
  return renames;
}

function timeProblem({ migration, committedAt }) {
  const time = idTime(migration);
  if (time === null) {
    return `${migration}: its id is not a yyyyMMddHHmmss UTC timestamp; ${regenerate}`;
  }
  if (time > committedAt + leewaySeconds) {
    return `${migration} is dated ${iso(time)}, after its commit at ${iso(committedAt)}: the tool never makes such an id; ${regenerate}`;
  }
  return null;
}

/**
 * The problems with migrations added on top of `existing` (ids already there, never checked themselves).
 * added: [{ migration: '<id>_<Name>', committedAt: seconds, designer: Designer file text or null }]
 * removed: ids that were there and are gone; renames: old id to new id, from the history rewrite.
 */
export function findProblems({ existing, added, removed = [], renames = new Map() }) {
  const problems = [];
  const addedIds = new Set(added.map((item) => item.migration));
  for (const id of removed) {
    const to = renames.get(id);
    if (to === undefined) {
      problems.push(`${id} was there and is gone: databases that applied it keep its id, so EF would run its replacement again. `
        + 'Never delete or rename an applied migration; a rename needs the history rewrite to list it (--renames)');
    } else if (!addedIds.has(to)) {
      problems.push(`${id} is renamed to ${to}, which isn't there`);
    }
  }
  // Ordinal, as EF orders migrations.
  const last = existing.reduce((max, id) => (max === undefined || id > max ? id : max), undefined);
  for (const item of added) {
    problems.push(designerProblem(item), timeProblem(item));
    if (last !== undefined && item.migration <= last) {
      problems.push(`${item.migration} sorts before ${last}, which is there already, so EF would run them out of order; ${regenerate}`);
    }
  }
  const byCommit = added.map((item, i) => ({ ...item, i })).sort((a, b) => a.committedAt - b.committedAt || a.i - b.i);
  for (let i = 1; i < byCommit.length; i++) {
    if (byCommit[i].migration < byCommit[i - 1].migration) {
      problems.push(`${byCommit[i].migration} was committed after ${byCommit[i - 1].migration} but sorts before it; ${regenerate}`);
    }
  }
  return problems.filter((p) => p !== null);
}

function git(...args) {
  return execFileSync('git', args, { // NOSONAR(S4036): the developer's own git, found as their shell finds it
    encoding: 'utf8', maxBuffer: 64 * 1024 * 1024, stdio: ['ignore', 'pipe', 'pipe'] });
}

const lines = (text) => text.split('\n').filter((l) => l !== '');
const baseName = (path) => path.slice(path.lastIndexOf('/') + 1);

/** The migration ids (no Designer files) among paths. */
function migrationsIn(paths) {
  return paths.map(baseName).filter((n) => !designerName.test(n)).map((n) => fileName.exec(n)?.[1]).filter(Boolean);
}

/** The merge base of ref and HEAD; when ref isn't a commit here (a push's all-zero "before", a force push), HEAD~1. */
function baseOf(ref) {
  try {
    if (/^0*$/.test(ref)) {
      throw new Error('no commit');
    }
    return git('merge-base', ref, 'HEAD').trim();
  } catch {
    console.error(`check-migrations: no base commit "${ref}"; checking the migrations HEAD added`);
    try {
      return git('rev-parse', '--verify', '-q', 'HEAD~1').trim();
    } catch {
      return null;
    }
  }
}

function fromBase(ref, dir, renamesFile) {
  const base = baseOf(ref);
  const head = migrationsIn(lines(git('ls-tree', '-r', '--name-only', 'HEAD', '--', dir)));
  const kept = new Set(head);
  const before = base === null ? [] : migrationsIn(lines(git('ls-tree', '-r', '--name-only', base, '--', dir)));
  const existing = before.filter((m) => kept.has(m));
  const removed = before.filter((m) => !kept.has(m));
  const known = new Set(existing);
  const range = base === null ? ['HEAD'] : [`${base}..HEAD`];
  const added = head.filter((m) => !known.has(m)).map((migration) => {
    const path = `${dir}/${migration}.cs`;
    // -m: a file can come in with a merge. The earliest commit counts: a pull request's merge commit is made much later.
    // --no-renames: a renamed or look-alike migration is still an added file.
    const times = lines(git('log', '-m', '--no-renames', '--diff-filter=A', '--format=%ct', ...range, '--', path)).map(Number);
    const committedAt = times.length > 0 ? Math.min(...times) : Number(git('log', '-1', '--format=%ct', 'HEAD').trim());
    return { migration, committedAt, designer: show(`HEAD:${dir}/${migration}.Designer.cs`) };
  });
  return { existing, added, removed, renames: renamesAt('HEAD:', renamesFile) };
}

function renamesAt(prefix, file) {
  return file === undefined ? new Map() : parseRenames(show(`${prefix}${file}`) ?? '');
}

function fromIndex(dir, renamesFile) {
  const index = migrationsIn(lines(git('ls-files', '--', dir)));
  const kept = new Set(index);
  let before = [];
  try {
    before = migrationsIn(lines(git('ls-tree', '-r', '--name-only', 'HEAD', '--', dir)));
  } catch {
    // No commit yet.
  }
  const existing = before.filter((m) => kept.has(m));
  const removed = before.filter((m) => !kept.has(m));
  const known = new Set(existing);
  const committedAt = Math.floor(Date.now() / 1000);
  const added = index
    .filter((m) => !known.has(m))
    .map((migration) => ({ migration, committedAt, designer: show(`:${dir}/${migration}.Designer.cs`) }));
  return { existing, added, removed, renames: renamesAt(':', renamesFile) };
}

function show(object) {
  try {
    return execFileSync('git', ['show', object], { // NOSONAR(S4036): the developer's own git, found as their shell finds it
      encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] });
  } catch {
    return null;
  }
}

function main(argv) {
  const option = (name) => {
    const i = argv.indexOf(name);
    return i >= 0 ? argv[i + 1] : undefined;
  };
  let dir = option('--dir');
  while (dir?.endsWith('/')) {
    dir = dir.slice(0, -1);
  }
  const ref = option('--base');
  if (dir === undefined || (ref === undefined) === !argv.includes('--staged')) {
    console.error('usage: check-migrations.mjs --dir <migrations folder> [--renames <file>] (--base <ref> | --staged)');
    return 2;
  }
  const renames = option("--renames");
  const found = ref === undefined ? fromIndex(dir, renames) : fromBase(ref, dir, renames);
  const problems = findProblems(found);
  if (problems.length > 0) {
    for (const p of problems) {
      console.error(`check-migrations: ${p}`);
    }
    return 1;
  }
  console.log(`check-migrations: ${found.added.length} new migration(s), all fine`);
  return 0;
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  process.exitCode = main(process.argv.slice(2));
}
