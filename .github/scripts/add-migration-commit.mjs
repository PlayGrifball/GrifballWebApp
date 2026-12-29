// node add-migration-commit.mjs   (the files add-migration.mjs collect wrote: /migration/files/..., deleted.txt)
//
// Commits them to the branch with GitHub's createCommitOnBranch mutation: one commit, verified (signed by GitHub) with the
// workflow's GITHUB_TOKEN, and only onto EXPECTED, the commit the migration was made on: if the branch has moved, GitHub
// refuses and nothing is written. Runs no code of the branch; reads only the files below that folder (the one add-migration.yml downloads the artifact into).
// Environment: GH_TOKEN, REPOSITORY (owner/name), BRANCH, EXPECTED (sha), NAME, ACTOR (who started the run), RUN_URL.
// Exit 0 committed, 1 refused or failed.
import { execFileSync } from 'node:child_process';
import { appendFileSync, existsSync, readdirSync, readFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, relative } from 'node:path';
import { pathToFileURL } from 'node:url';

const ALLOWED = /^GrifballWebApp\.Migrations\.(SqlServer|Postgres|Sqlite)\/Migrations\/[A-Za-z0-9_.]+\.cs$/;
export const MUTATION = 'mutation($input: CreateCommitOnBranchInput!) { createCommitOnBranch(input: $input) { commit { oid url } } }';

export class Refused extends Error {}

function filesBelow(root, dir = root) {
  return readdirSync(dir, { withFileTypes: true }).flatMap(e => e.isDirectory() ? filesBelow(root, join(dir, e.name)) : [relative(root, join(dir, e.name))]).sort();
}

/** The mutation's payload: the files as base64 additions, the deleted paths, onto the expected head. */
export function payload({ dir, repository, branch, expected, name, actor, runUrl }) {
  if (!/^[A-Z][A-Za-z0-9]*$/.test(name)) throw new Refused(`bad migration name: ${name}`);
  const files = filesBelow(join(dir, 'files'));
  const deleted = (existsSync(join(dir, 'deleted.txt')) ? readFileSync(join(dir, 'deleted.txt'), 'utf8') : '').split('\n').filter(Boolean);
  if (files.length === 0) throw new Refused(`nothing to commit under ${dir}/files`);
  for (const f of [...files, ...deleted]) if (!ALLOWED.test(f)) throw new Refused(`refusing to commit ${f}: not a file of a Migrations folder`);
  return {
    query: MUTATION,
    variables: { input: {
      branch: { repositoryNameWithOwner: repository, branchName: branch },
      expectedHeadOid: expected,
      message: { headline: `feat: add the ${name} migration`, body: `Made by the Add migration workflow, started by ${actor}: ${runUrl}` },
      fileChanges: {
        additions: files.map(path => ({ path, contents: readFileSync(join(dir, 'files', path)).toString('base64') })),
        deletions: deleted.map(path => ({ path })),
      },
    } },
  };
}

export const doneSummary = ({ name, branch, oid, url }) => `## Committed

The ${name} migration is on \`${branch}\` as [${oid.slice(0, 9)}](${url}).

A commit made with the workflow's token starts no other workflows, so **the pull request's checks have not run on it**.
The next push starts them. From your clone:

\`\`\`sh
git pull
git commit --allow-empty -m 'ci: run the checks'
git push
\`\`\`
`;

function main() {
  const env = process.env;
  const dir = join(env.RUNNER_TEMP ?? tmpdir(), 'migration');
  for (const v of ['GH_TOKEN', 'REPOSITORY', 'BRANCH', 'EXPECTED', 'NAME', 'ACTOR', 'RUN_URL']) if (!env[v]) throw new Refused(`${v} is not set`);
  const gh = (args, input) => execFileSync('gh', args, { // NOSONAR(S4036): the runner's own gh, found as its shell finds it
    encoding: 'utf8', input, maxBuffer: 1 << 28 });
  const body = payload({ dir, repository: env.REPOSITORY, branch: env.BRANCH, expected: env.EXPECTED, name: env.NAME, actor: env.ACTOR, runUrl: env.RUN_URL });
  // Say plainly that the branch moved, before GitHub's own message would
  const now = gh(['api', `repos/${env.REPOSITORY}/git/ref/heads/${env.BRANCH}`, '--jq', '.object.sha']).trim();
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
    console.error(`::error title=${title}::${error.message}`);
    process.exitCode = 1;
  }
}
