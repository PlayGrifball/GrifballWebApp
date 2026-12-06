#!/usr/bin/env node
// Checks that the template rule against a native <select> (eslint.config.mjs, docs/frontend.md) still catches one, so a
// change to the config, angular-eslint or its inline template processor can't turn it off without a failure:
// `npm run lint` runs it after ESLint. Each case lints a template as a real file of src/app would hold it, and expects
// an error or none.
import { readFileSync, readdirSync } from 'node:fs';
import { join } from 'node:path';
import { ESLint } from 'eslint';

const RULE = 'no-restricted-syntax';
const component = template => [
  "import { Component } from '@angular/core';",
  `@Component({ selector: 'app-case', template: ${JSON.stringify(template)} })`,
  'export class CaseComponent {}',
].join('\n');

// allow or deny, what the case is, the template
const CASES = [
  ['deny', 'a select', '<select><option value="a">A</option></select>'],
  ['deny', 'a select dressed as a Material field', '<mat-form-field><select matNativeControl formControlName="a"></select></mat-form-field>'],
  ['deny', 'a select in a block', '@if (shown) { <label>Pick @for (a of all; track a) { <select></select> }</label> }'],
  ['deny', 'a select with a structural directive', '<select *ngIf="shown"></select>'],
  ['deny', 'a select in an ng-template', '<ng-template><select multiple></select></ng-template>'],
  ['deny', 'a select in capitals', '<SELECT></SELECT>'],
  ['allow', 'a mat-select', '<mat-form-field><mat-select><mat-option value="a">A</mat-option></mat-select></mat-form-field>'],
  ['allow', 'an element or attribute with select in its name', '<app-select></app-select><input list="a" data-select><mat-select-trigger></mat-select-trigger>'],
];
// Each template as a file of its own, and inline in a component
const files = CASES.flatMap(([verdict, name, template]) => [
  [verdict, `${name} (template file)`, 'src/app/shared/verifyCase.component.html', template],
  [verdict, `${name} (inline template)`, 'src/app/shared/verifyCase.component.ts', component(template)],
]);

// Only this rule, and no types: a case's file isn't in the TypeScript project
const eslint = new ESLint({
  cwd: import.meta.dirname,
  ruleFilter: ({ ruleId }) => ruleId === RULE,
  overrideConfig: { files: ['src/**/*.ts'], languageOptions: { parserOptions: { project: null } } },
});
let failures = 0;
for (const [verdict, name, filePath, code] of files) {
  const [result] = await eslint.lintText(code, { filePath });
  const errors = result.messages.filter(m => m.ruleId === RULE && m.severity === 2);
  const fatal = result.messages.filter(m => m.fatal);
  const ok = fatal.length === 0 && (verdict === 'allow' ? errors.length === 0 : errors.length > 0);
  if (!ok) {
    failures++;
    const expected = verdict === 'allow' ? 'no error' : `an error from ${RULE}`;
    console.error(`FAIL ${name}\n  expected ${expected}, got:`);
    for (const m of [...fatal, ...errors])
      console.error(`  ${m.ruleId ?? 'fatal'}: ${m.message}`);
    if (fatal.length === 0 && errors.length === 0)
      console.error('  none');
  }
}
console.log(`${files.length - failures}/${files.length} template cases as expected`);

// ESLint doesn't see inside an ICU expression, and an eslint-disable comment turns the rule off: the source is searched too
const NATIVE_SELECT = /<select(?=[\s/>])/i;
const TEXT_CASES = [
  [true, 'a select inside an ICU expression', '{count, plural, =0 {<select></select>} other {none}}'],
  [true, 'a select under an eslint-disable comment', '<!-- eslint-disable -->\n<select\n  id="a"></select>'],
  [false, 'a mat-select and an element with select in its name', '<mat-select></mat-select><app-select></app-select><select-all />'],
];
for (const [found, name, text] of TEXT_CASES) {
  if (NATIVE_SELECT.test(text) !== found) {
    failures++;
    console.error(`FAIL the source search: ${name}`);
  }
}
const src = join(import.meta.dirname, 'src');
const sources = readdirSync(src, { recursive: true }).filter(path => /\.(html|ts)$/.test(path) && !path.endsWith('.spec.ts'));
for (const path of sources) {
  if (NATIVE_SELECT.test(readFileSync(join(src, path), 'utf8'))) {
    failures++;
    console.error(`FAIL src/${path} has a native <select>: use <mat-select> (docs/frontend.md)`);
  }
}
console.log(`${sources.length} source files searched for a native <select>`);
process.exitCode = failures ? 1 : 0;
