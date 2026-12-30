// node add-migration-commit.mjs   (the files add-migration.mjs collect wrote, downloaded to $RUNNER_TEMP/migration:
// files/<path>... and deleted.txt)
//
// Commits them to the branch with GitHub's createCommitOnBranch mutation: one commit, verified (signed by GitHub) with the
// workflow's GITHUB_TOKEN, and only onto EXPECTED, the commit the migration was made on: if the branch has moved, GitHub
// refuses and nothing is written. It does not trust the artifact: before committing it compares the files with the default
// branch's Migrations folders (read through the API with the job's own token) and refuses
//   - a path outside a project's Migrations folder (no subfolders), or anything but a regular file;
//   - an addition that the default branch has already, except a GrifballContextModelSnapshot.cs;
//   - a deletion of a file the default branch has;
//   - anything but, per project, one new <14 digits>_<Name>.cs with its .Designer.cs, and the snapshot;
//   - more files or bytes than a migration can have.
// Environment: GH_TOKEN, REPOSITORY (owner/name), BRANCH, DEFAULT_BRANCH, EXPECTED (sha), NAME, ACTOR, RUN_URL.
// Exit 0 committed, 1 refused or failed.
import { execFileSync } from 'node:child_process';
import { appendFileSync, existsSync, lstatSync, readdirSync, readFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, relative } from 'node:path';
import { pathToFileURL } from 'node:url';
import { escapeAnnotation, migrationsDir, PROVIDERS } from './add-migration.mjs';

const ALLOWED = /^GrifballWebApp\.Migrations\.(SqlServer|Postgres|Sqlite)\/Migrations\/[A-Za-z0-9_.]+\.cs$/;
const SNAPSHOT = 'GrifballContextModelSnapshot.cs';
export const LIMITS = { fileBytes: 8 * 1024 * 1024, totalBytes: 24 * 1024 * 1024, additions: 9, deletions: 60 };
export const MUTATION = 'mutation($input: CreateCommitOnBranchInput!) { createCommitOnBranch(input: $input) { commit { oid url } } }';

export class Refused extends Error {}

const encodePath = ref => ref.split('/').map(encodeURIComponent).join('/');

function filesBelow(root, dir = root) {
  return readdirSync(dir, { withFileTypes: true }).flatMap(e => e.isDirectory() ? filesBelow(root, join(dir, e.name)) : [relative(root, join(dir, e.name))]).sort();
}

const byName = (x, y) => x.localeCompare(y);

/** One file as the artifact has it: regular, in a Migrations folder, not big. */
function verifyFile(f) {
  if (!ALLOWED.test(f.path)) throw new Refused(`refusing to commit ${f.path}: not a file of a Migrations folder`);
  if (!f.regular) throw new Refused(`refusing to commit ${f.path}: not a regular file`);
  if (f.size > LIMITS.fileBytes) throw new Refused(`refusing to commit ${f.path}: ${f.size} bytes is more than a migration file has (at most ${LIMITS.fileBytes})`);
}

/** The files as the artifact has them, and the deletions: each in its place, and not too many bytes together. */
function verifyFiles(files, deleted) {
  if (files.length === 0) throw new Refused('nothing to commit');
  if (files.length > LIMITS.additions || deleted.length > LIMITS.deletions) throw new Refused(`too many files: ${files.length} to add and ${deleted.length} to delete (at most ${LIMITS.additions} and ${LIMITS.deletions})`);
  files.forEach(verifyFile);
  const total = files.reduce((sum, f) => sum + f.size, 0);
  if (total > LIMITS.totalBytes) throw new Refused(`the files are ${total} bytes together (at most ${LIMITS.totalBytes})`);
  for (const path of deleted) if (!ALLOWED.test(path)) throw new Refused(`refusing to delete ${path}: not a file of a Migrations folder`);
}

/** One project: what it adds and deletes against the default branch's files, and that it is the one new migration. */
function verifyProject({ provider, files, deleted, onMaster, name }) {
  const dir = `${migrationsDir(provider)}/`;
  const added = files.map(f => f.path).filter(p => p.startsWith(dir)).map(p => p.slice(dir.length));
  for (const file of added) if (onMaster.has(file) && file !== SNAPSHOT) throw new Refused(`refusing to commit ${dir}${file}: the default branch has it already, and its migrations are never changed`);
  for (const path of deleted.filter(p => p.startsWith(dir))) if (onMaster.has(path.slice(dir.length))) throw new Refused(`refusing to delete ${path}: the default branch has it`);
  const migrations = added.filter(file => new RegExp(`^\\d{14}_${name}\\.cs$`).test(file));
  if (migrations.length !== 1) throw new Refused(`${provider}: expected one new migration named ${name}, found ${migrations.length}`);
  const id = migrations[0].replace(/\.cs$/, '');
  const want = [`${id}.cs`, `${id}.Designer.cs`, SNAPSHOT].sort(byName);
  const found = [...added].sort(byName);
  if (want.join() !== found.join()) throw new Refused(`${provider}: expected exactly ${want.join(', ')}, found ${found.join(', ')}`);
}

/**
 * Throws Refused unless the changes are what add-migration.mjs makes: see the header. `files` are {path, size, regular}
 * (as lstat saw them), `deleted` paths, `master` a Map of provider to the file names the default branch has in its
 * Migrations folder.
 */
export function verify({ files, deleted, master, name }) {
  if (!/^[A-Z][A-Za-z0-9]*$/.test(name)) throw new Refused(`bad migration name: ${name}`);
  verifyFiles(files, deleted);
  for (const provider of PROVIDERS) verifyProject({ provider, files, deleted, onMaster: master.get(provider) ?? new Set(), name });
}

/** The mutation's payload: the files as base64 additions, the deleted paths, onto the expected head. */
export function payload({ dir, repository, branch, expected, name, actor, runUrl, master }) {
  const files = filesBelow(join(dir, 'files')).map(path => {
    const stat = lstatSync(join(dir, 'files', path));
    return { path, size: stat.size, regular: stat.isFile() };
  });
  const deletedFile = join(dir, 'deleted.txt');
  const deleted = (existsSync(deletedFile) ? readFileSync(deletedFile, 'utf8') : '').split('\n').filter(Boolean);
  verify({ files, deleted, master, name });
  return {
    query: MUTATION,
    variables: { input: {
      branch: { repositoryNameWithOwner: repository, branchName: branch },
      expectedHeadOid: expected,
      message: { headline: `feat: add the ${name} migration`, body: `Made by the Add migration workflow, started by ${actor}: ${runUrl}` },
      fileChanges: {
        additions: files.map(({ path }) => ({ path, contents: readFileSync(join(dir, 'files', path)).toString('base64') })),
        deletions: deleted.map(path => ({ path })),
      },
    } },
  };
}

export const doneSummary = ({ name, branch, oid, url }) => `## Committed

The ${name} migration is on \`${branch}\` as [${oid.slice(0, 9)}](${url}).

A commit made with the workflow's token does not start the checks as a push does. For a branch with an open pull request GitHub
creates the checks' runs but they **wait for approval**: open the pull request, and under Checks (or on its Actions runs)
choose **Approve workflows to run** ([GitHub's explanation](https://docs.github.com/en/actions/concepts/security/github_token)).
If no run is waiting (no open pull request, or none appeared), a push of yours starts them. From your clone:

\`\`\`sh
git pull
git commit --allow-empty -m 'ci: run the checks'
git push
\`\`\`
`;

function main() {
  const env = process.env;
  const dir = join(env.RUNNER_TEMP ?? tmpdir(), 'migration');
  for (const v of ['GH_TOKEN', 'REPOSITORY', 'BRANCH', 'DEFAULT_BRANCH', 'EXPECTED', 'NAME', 'ACTOR', 'RUN_URL']) if (!env[v]) throw new Refused(`${v} is not set`);
  if (env.BRANCH === env.DEFAULT_BRANCH) throw new Refused(`${env.BRANCH} is the default branch: a migration is never committed straight to it`);
  const gh = (args, input) => execFileSync('gh', args, { // NOSONAR(S4036): the runner's own gh, found as its shell finds it
    encoding: 'utf8', input, maxBuffer: 1 << 28 });
  // The default branch's files, read with the job's own token: what the artifact must not touch
  const master = new Map(PROVIDERS.map(provider => [provider, new Set(gh(['api', `repos/${env.REPOSITORY}/git/trees/${encodePath(env.DEFAULT_BRANCH)}:${migrationsDir(provider)}`, '--jq', '.tree[].path']).split('\n').filter(Boolean))]));
  const body = payload({ dir, repository: env.REPOSITORY, branch: env.BRANCH, expected: env.EXPECTED, name: env.NAME, actor: env.ACTOR, runUrl: env.RUN_URL, master });
  // Say plainly that the branch moved, before GitHub's own message would
  const now = gh(['api', `repos/${env.REPOSITORY}/git/ref/heads/${encodePath(env.BRANCH)}`, '--jq', '.object.sha']).trim();
  if (now !== env.EXPECTED) throw new Refused(`${env.BRANCH} is at ${now}, but the migration was made on ${env.EXPECTED}. Nothing was committed: run the workflow again.`, { cause: 'moved' });
  const result = JSON.parse(gh(['api', 'graphql', '--input', '-'], JSON.stringify(body)));
  const commit = result.data?.createCommitOnBranch?.commit;
  if (!commit?.oid) throw new Refused(`GitHub made no commit: ${JSON.stringify(result)}`);
  console.log(`Committed ${commit.oid} to ${env.BRANCH}: ${commit.url}`);
  if (env.GITHUB_STEP_SUMMARY) appendFileSync(env.GITHUB_STEP_SUMMARY, doneSummary({ name: env.NAME, branch: env.BRANCH, ...commit }));
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  try { main(); }
  catch (error) {
    const title = error.cause === 'moved' ? 'The branch moved' : 'Not committed';
    console.error(`::error title=${title}::${escapeAnnotation(error.message)}`);
    process.exitCode = 1;
  }
}
