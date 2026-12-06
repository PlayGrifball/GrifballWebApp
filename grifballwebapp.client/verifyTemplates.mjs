#!/usr/bin/env node
// Checks that the template rule against a native <select> (eslint.config.mjs, docs/frontend.md) still catches one, so a
// change to the config, angular-eslint or its inline template processor can't turn it off without a failure:
// `npm run lint` runs it after ESLint. Each case lints a template as a real file of src/app would hold it, and expects
// an error or none.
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
process.exitCode = failures ? 1 : 0;
