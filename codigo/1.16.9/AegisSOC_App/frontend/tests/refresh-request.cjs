const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const ts = require('typescript');
const { createRequire } = require('node:module');
const { TestScheduler } = require('rxjs/testing');
const { finalize } = require('rxjs');
const file = path.resolve(__dirname, '../src/app/core/refresh-request.ts');
const compiled = ts.transpileModule(fs.readFileSync(file, 'utf8'), { compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022 } }).outputText;
const context = { exports: {}, require: createRequire(file) };
vm.runInNewContext(compiled, context);
const { RefreshRequest } = context.exports;
let assertions = 0;
function check(condition, message) { assert.ok(condition, message); assertions++; }
function scenario(run) { new TestScheduler(assert.deepEqual).run(run); }
scenario(({ cold, flush }) => {
  const request = new RefreshRequest(() => {}, 100);
  const values = []; let cancelled = false;
  request.run(cold('----------a|').pipe(finalize(() => cancelled = true)), { next: v => values.push(v) }, true);
  request.run(cold('--b|'), { next: v => values.push(v) });
  request.run(cold('c|'), { next: v => values.push(v) }, true);
  check(cancelled, 'Manual refresh cancels the automatic request');
  check(request.loading, 'Loading is visible immediately');
  flush();
  check(values.join() === "b" && !request.loading, "The timer cannot interrupt a manual refresh");
});
scenario(({ cold, flush }) => {
  const request = new RefreshRequest(() => {}, 10); let timedOut = false;
  request.run(cold('--------------------a|'), { error: e => timedOut = e.name === 'TimeoutError' });
  flush(); check(timedOut && !request.loading, 'A stalled request times out and releases refresh');
  const values = [];
  request.run(cold('-r|'), { next: v => values.push(v) });
  flush(); check(values.join() === 'r' && !request.loading, 'Manual refresh works after a timeout');
});
scenario(({ cold, flush }) => {
  const request = new RefreshRequest(() => {}); const values = [];
  request.run(cold('-----a|'), { next: v => values.push(v) });
  request.run(cold('-b|'), { next: v => values.push(v) });
  flush(); check(values.join() === 'b', 'Repeated clicks keep only the latest response');
  request.run(cold('-c|'), { next: v => values.push(v) }); request.destroy(); flush();
  check(values.join() === 'b' && !request.loading, 'Leaving a view cancels its pending request');
});
console.log(`PASS: ${assertions} refresh checks`);
