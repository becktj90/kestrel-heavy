// Audit M-17: landing-leg kind sets the first-stage leg mass fraction in the web mass model.
const assert = require('node:assert');
const path = require('node:path');
const test = require('node:test');
const js = path.join(__dirname, '..', 'web', 'js');
const load = async () => ({
  ...(await import(path.join(js, 'vehicle/mass.js'))),
  ...(await import(path.join(js, 'data/presets.js'))),
});

const LIGHT = 1.06, HEAVY = 1.09;

/** Stage-1 dry mass of a stock clone with the given landing/legs blocks. Grid fins and RCS stay off: they are added after the leg fraction. */
async function dryWith(landing, legs) {
  const { PRESET_BY_ID, stageMasses } = await load();
  const d = structuredClone(PRESET_BY_ID.stock);
  d.landing = { gridFins: false, rcs: false, ...landing };
  if (legs) d.legs = legs; else delete d.legs;
  return stageMasses(d)[0].dry;
}

async function assertFraction(landing, legs, factor) {
  const bare = await dryWith({ legs: false });
  const dry = await dryWith(landing, legs);
  assert.ok(Math.abs(dry / bare - factor) < 1e-12, `expected x${factor}, got x${dry / bare}`);
}

test('light and missing leg kind add 6% to stage-1 dry mass', async () => {
  await assertFraction({ legs: true }, undefined, LIGHT);
  await assertFraction({ legs: true }, {}, LIGHT);
  await assertFraction({ legs: true }, { kind: 'light' }, LIGHT);
  await assertFraction({ legs: true, legsKind: 'light' }, undefined, LIGHT);
});

test('heavy legs via design.legs.kind add 9%', async () => {
  await assertFraction({ legs: true }, { kind: 'heavy' }, HEAVY);
});

test('heavy legs via the legacy design.landing.legsKind add 9%', async () => {
  await assertFraction({ legs: true, legsKind: 'heavy' }, undefined, HEAVY);
});

test('legs.kind takes precedence over landing.legsKind', async () => {
  await assertFraction({ legs: true, legsKind: 'heavy' }, { kind: 'light' }, LIGHT);
  await assertFraction({ legs: true, legsKind: 'light' }, { kind: 'heavy' }, HEAVY);
});

test('disabled legs add nothing, whatever the kind says', async () => {
  const bare = await dryWith({ legs: false });
  assert.strictEqual(await dryWith({ legs: false }, { kind: 'heavy' }), bare);
  assert.strictEqual(await dryWith({ legs: false, legsKind: 'heavy' }), bare);
});
