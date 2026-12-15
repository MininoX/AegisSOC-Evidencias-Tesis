const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const ts = require('typescript');
const file = path.resolve(__dirname, '../src/app/core/public-ip.service.ts');
const compiled = ts.transpileModule(fs.readFileSync(file, 'utf8'), { compilerOptions: {
  module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022, experimentalDecorators: true,
} }).outputText;
function service(fetch) {
  const context = { exports: {}, require: () => ({ Injectable: () => target => target }), fetch, AbortSignal, Date };
  vm.runInNewContext(compiled, context);
  return new context.exports.PublicIpService();
}
(async () => {
  let calls = 0;
  const working = service(async (url, options) => {
    calls++;
    assert.equal(url, 'https://api64.ipify.org?format=json');
    assert.equal(options.credentials, 'omit');
    assert.equal(options.referrerPolicy, 'no-referrer');
    assert.ok(options.signal);
    return { ok: true, json: async () => ({ ip: '8.8.8.8' }) };
  });
  assert.deepEqual(await Promise.all([working.get(), working.get()]), ['8.8.8.8','8.8.8.8']);
  assert.equal(await working.get(), '8.8.8.8');
  assert.equal(calls, 1, 'Concurrent requests share a lookup and cached result');
  for (const fetch of [async () => { throw Error('offline'); }, async () => ({ok: false}),
    async () => ({ok: true, json: async () => { throw Error('bad JSON'); }}),
    async () => ({ok: true, json: async () => ({ip:'invalid\r\nheader'})})]) {
    assert.equal(await service(fetch).get(), '', 'Lookup failure does not prevent API requests');
  }
  console.log('PASS: public IP caching, privacy and unavailable-service cases');
})().catch(error => { console.error(error); process.exitCode = 1; });
