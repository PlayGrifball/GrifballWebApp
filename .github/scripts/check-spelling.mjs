#!/usr/bin/env node
// American English only, run from the repository root:
//   git ls-files -z --cached --others --exclude-standard | node .github/scripts/check-spelling.mjs
// Every file listed (NUL-separated, on stdin) that is text is read for the British spellings in
// .github/spelling/banned.txt; each one found fails,
// as a ::error annotation on its line naming the American spelling. .github/spelling/allowed.txt lists the British
// spellings something outside the app owns (an HTML attribute, a library's or GitHub's own names, migrations already
// on master), each where it is; an entry that no longer allows anything fails too, so the list stays exact.
//
// banned.txt, one per line: <British> <American>, the American as the error names it (its base form). The British side is lowercase letters, optionally with (a|b) or (a|b)? groups
// for its endings. It is found in any case (colour, Colour, COLOUR) and inside names (badColour, isCancelledBy).
// A leading ^ means only at the start of a word or name part (grey and isGrey, not ogrey), a trailing $ only at its end
// (spelt, not spelter).
// allowed.txt, one per line: <path glob><TAB><regular expression>. A hit is allowed when it lies inside a match of the
// expression on its line, in a file the glob matches (** any directories, * anything but /).
import { readFileSync } from 'node:fs';
import { resolve, sep } from 'node:path';

const root = process.cwd();
const configDir = '.github/spelling/';

const lines = file => readFileSync(resolve(root, file), 'utf8').split('\n')
  .map((line, i) => ({ line, n: i + 1 })).filter(({ line }) => line.trim() && !line.startsWith('#'));

const upperFirst = s => s[0].toUpperCase() + s.slice(1);

const banned = lines(configDir + 'banned.txt').map(({ line, n }) => {
  const [british, american] = line.trim().split(/\s+/);
  const m = /^(\^?)([a-z][a-z()|?]*)(\$?)$/.exec(british ?? '');
  if (!m || !american) throw new Error(`banned.txt:${n}: expected "<british> <american>", got "${line}"`);
  const [, start, word, end] = m;
  // Lowercase (colour, or a name's part after a lowercase letter: nocolour), Capitalized (Colour, badColour), UPPER.
  const variants = [
    `${start ? '(?<![A-Za-z])' : ''}${word}${end ? '(?![a-z])' : ''}`,
    `${start ? '(?<![A-Z])' : ''}${upperFirst(word)}${end ? '(?![a-z])' : ''}`,
    `${start ? '(?<![A-Z])' : ''}${word.toUpperCase()}${end ? '(?![A-Z])' : ''}`,
  ];
  // Its letters before any group: a file without them (in any case) is not read for it, line by line.
  return { british: word, american, prefix: word.split('(')[0], pattern: new RegExp(variants.join('|'), 'g') };
});

function globToRegExp(glob) {
  let re = '';
  for (let i = 0; i < glob.length; i++) {
    if (glob.startsWith('**/', i)) { re += '(?:.*/)?'; i += 2; }
    else if (glob.startsWith('**', i)) { re += '.*'; i++; }
    else if (glob[i] === '*') re += '[^/]*';
    else re += glob[i].replace(/[.+?^${}()|[\]\\]/g, '\\$&');
  }
  return new RegExp(`^${re}$`);
}

const allowed = lines(configDir + 'allowed.txt').map(({ line, n }) => {
  const tab = line.indexOf('\t');
  if (tab < 0) throw new Error(`allowed.txt:${n}: expected "<path glob><TAB><regular expression>", got "${line}"`);
  return { n, text: line, path: globToRegExp(line.slice(0, tab)), pattern: new RegExp(line.slice(tab + 1), 'g'), used: false };
});

// The repository's own files only: a listed path that leads outside it fails.
const files = readFileSync(0, 'utf8').split('\0').filter(f => f && !f.startsWith(configDir));
const outside = files.filter(f => !resolve(root, f).startsWith(root + sep));
if (outside.length) {
  console.log(`::error title=Spelling::paths outside the repository: ${outside.join(', ')}`);
  process.exit(1);
}

const found = [];
for (const file of files) {
  let content;
  try { content = readFileSync(resolve(root, file)); } catch { continue; } // deleted in the work tree
  if (content.subarray(0, 8000).includes(0)) continue; // binary
  const allows = allowed.filter(a => a.path.test(file));
  const text = content.toString('utf8');
  const lower = text.toLowerCase();
  const words = banned.filter(b => lower.includes(b.prefix));
  if (!words.length) continue;
  text.split('\n').forEach((line, i) => {
    for (const { british, american, pattern } of words) {
      for (const hit of line.matchAll(pattern)) {
        const [from, to] = [hit.index, hit.index + hit[0].length];
        const allow = allows.find(a => [...line.matchAll(a.pattern)].some(m => m.index <= from && to <= m.index + m[0].length));
        if (allow) { allow.used = true; continue; }
        found.push({ file, line: i + 1, word: hit[0], british, american });
      }
    }
  });
}

// Workflow commands: a property escapes % CR LF : and , (a path may hold them), a message % CR LF.
const message = s => s.replaceAll('%', '%25').replaceAll('\r', '%0D').replaceAll('\n', '%0A');
const property = s => message(s).replaceAll(':', '%3A').replaceAll(',', '%2C');

for (const f of found)
  console.log(`::error file=${property(f.file)},line=${f.line},title=British spelling::"${f.word}" is British spelling; use the American (${f.american})`);
const stale = allowed.filter(a => !a.used);
for (const a of stale)
  console.log(`::error file=${configDir}allowed.txt,line=${a.n},title=Spelling allowance unused::nothing it allows is left; remove it: ${message(a.text)}`);

if (found.length || stale.length) {
  console.log(`\n${found.length} British spelling(s), ${stale.length} unused allowance(s).`);
  console.log(`Use the American spelling. Only a name the app doesn't own (a library's, a standard's, GitHub's) goes in ${configDir}allowed.txt.`);
  process.exit(1);
}
console.log(`American English throughout (${files.length} files).`);
