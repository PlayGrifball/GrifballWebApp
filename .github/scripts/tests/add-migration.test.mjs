// Tests of the pure parts of add-migration.mjs: node --test .github/scripts/tests/add-migration.test.mjs
// (the paths below are fixtures for the parser; no migration is made here)
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { escapeAnnotation, isEmpty, methodBody, newMigrations, parseStatus, summary } from '../add-migration.mjs';
import { Refused, verify } from '../add-migration-commit.mjs';

const empty = `namespace X;
public partial class Foo : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {

    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // nothing
    }
}`;
const full = `public partial class Foo : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "Url", table: "T", defaultValue: "{x}");
        migrationBuilder.Sql("UPDATE T SET A = '{'");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "Url", table: "T");
    }
}`;
const file = (provider, name) => `GrifballWebApp.Migrations.${provider}/Migrations/${name}`;

test('methodBody: the braces of Up and Down, strings with braces inside', () => {
  assert.equal(isEmpty(methodBody(empty, 'Up')), true);
  assert.equal(isEmpty(methodBody(empty, 'Down')), true, 'a comment alone is empty');
  assert.match(methodBody(full, 'Up'), /AddColumn[\s\S]*UPDATE T SET A = '\{'/);
  assert.equal(isEmpty(methodBody(full, 'Up')), false);
  assert.equal(methodBody(full, 'Down').trim(), 'migrationBuilder.DropColumn(name: "Url", table: "T");');
  assert.equal(methodBody('class A {}', 'Up'), null);
  assert.equal(isEmpty(null), false);
});

test('newMigrations: one new migration per project, not a Designer or the snapshot', () => {
  const lines = ['SqlServer', 'Postgres', 'Sqlite'].flatMap(p => [
    `A\t${file(p, 'X.cs')}`,
    `A\t${file(p, 'X.Designer.cs')}`,
    `M\t${file(p, 'GrifballContextModelSnapshot.cs')}`,
  ]);
  const found = newMigrations(parseStatus(lines.join('\n') + '\n'));
  assert.deepEqual(found.map(f => f.provider), ['SqlServer', 'Postgres', 'Sqlite']);
  assert.equal(found[1].path, file('Postgres', 'X.cs'));
});

test('newMigrations: a project with none, or with two, is an error naming it', () => {
  const one = p => `A\t${file(p, 'X.cs')}`;
  assert.throws(() => newMigrations(parseStatus([one('SqlServer'), one('Postgres')].join('\n'))), /Sqlite: expected one new migration, found 0/);
  const two = `${one('SqlServer')}\nA\t${file('SqlServer', 'Y.cs')}\n${one('Postgres')}\n${one('Sqlite')}`;
  assert.throws(() => newMigrations(parseStatus(two)), /SqlServer: expected one new migration, found 2/);
});

test('summary: the files, the removed ones, each project\'s Up body', () => {
  const text = summary({ name: 'AddUrl', files: ['a.cs'], deleted: ['old.cs'], ups: [{ provider: 'Sqlite', up: '\n  x();\n' }, { provider: 'Postgres', up: '' }] });
  assert.match(text, /## Migration AddUrl/);
  assert.match(text, /- `a\.cs`/);
  assert.match(text, /earlier migration[\s\S]*- `old\.cs`/);
  assert.match(text, /### Sqlite: Up\n\n```csharp\nx\(\);\n```/);
  assert.match(text, /### Postgres: Up[\s\S]*\/\/ \(empty\)/);
});

test('escapeAnnotation: newlines and percent signs, so an annotation stays one line', () => {
  assert.equal(escapeAnnotation('a\nb\r100%'), 'a%0Ab%0D100%25');
});

test('verify: only the new migration, its Designer and the snapshot, nothing master has, nothing odd', () => {
  const dir = p => `GrifballWebApp.Migrations.${p}/Migrations`;
  const good = ['SqlServer', 'Postgres', 'Sqlite'].flatMap(p => ['20261230101010_AddUrl.cs', '20261230101010_AddUrl.Designer.cs', 'GrifballContextModelSnapshot.cs']
    .map(f => ({ path: `${dir(p)}/${f}`, size: 100, regular: true })));
  const master = new Map(['SqlServer', 'Postgres', 'Sqlite'].map(p => [p, new Set(['20250101000000_Initial.cs', 'GrifballContextModelSnapshot.cs'])]));
  const args = (over = {}) => ({ files: good, deleted: [], master, name: 'AddUrl', ...over });
  assert.doesNotThrow(() => verify(args()));
  assert.throws(() => verify(args({ deleted: [`${dir('Sqlite')}/20250101000000_Initial.cs`] })), Refused);
  assert.throws(() => verify(args({ files: [...good.slice(1), { path: `${dir('SqlServer')}/20250101000000_Initial.cs`, size: 1, regular: true }] })), /default branch has it already/);
  assert.throws(() => verify(args({ files: good.map((f, i) => (i === 0 ? { ...f, regular: false } : f)) })), /not a regular file/);
  assert.throws(() => verify(args({ files: good.map((f, i) => (i === 2 ? { ...f, size: 9e6 } : f)) })), /more than a migration file has/);
});
