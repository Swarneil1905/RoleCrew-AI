import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import { test } from 'node:test';

// Golden tests wait for an event, not a fixed few seconds: a slow CI runner turned those waits into System.TimeoutException (UI-58).
test('golden tests wait with the shared Patience limit, not a fixed number of seconds', () => {
  const folder = new URL('../RoleCrew.Tests.Golden/', import.meta.url);
  const fixed = readdirSync(folder).filter(name => name.endsWith('.cs')).flatMap(name => readFileSync(new URL(name, folder), 'utf8').split(/\r?\n/)
    .map((line, index) => [name + ':' + (index + 1), line]).filter(([, line]) => /(WaitAsync|CancellationTokenSource)\(TimeSpan\.FromSeconds\(\d/.test(line)).map(([where]) => where));
  assert.deepEqual(fixed, []);
});
