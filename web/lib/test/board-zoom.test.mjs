import test from 'node:test';
import assert from 'node:assert/strict';
import { clampZoom, fitCeiling, zoomLimits, SETTINGS } from '../board-zoom.mjs';
import { fitView, getZoomLimits, setZoomLimits, zoomAt } from '../../app/geometry.js';

test('the defaults are 20 % to 200 %', () => {
  assert.deepEqual(zoomLimits(), { min: 0.2, max: 2 });
  assert.deepEqual(getZoomLimits(), { min: 0.2, max: 2 });
  assert.deepEqual(SETTINGS.map((s) => [s.title, s.min, s.max, s.fallback]), [['Board zoom out to (%)', 1, 200, 20], ['Board zoom in to (%)', 1, 200, 200]]);
});

test('each limit is held within 1 and 200 percent, and a bad value falls back to its default', () => {
  assert.deepEqual(zoomLimits(0, 500), { min: 0.01, max: 2 });
  assert.deepEqual(zoomLimits(-5, 1), { min: 0.01, max: 0.01 });
  assert.deepEqual(zoomLimits(1, 200), { min: 0.01, max: 2 });
  assert.deepEqual(zoomLimits('x', undefined), { min: 0.2, max: 2 });
});

test('swapped limits are put in order', () => {
  assert.deepEqual(zoomLimits(150, 50), { min: 0.5, max: 1.5 });
});

test('zooming keeps to the limits, in every direction, and fit never goes past 150 % or the limits', () => {
  const limits = zoomLimits(50, 120);
  assert.equal(clampZoom(0.01, limits), 0.5);
  assert.equal(clampZoom(9, limits), 1.2);
  assert.equal(clampZoom(0.9, limits), 0.9);
  assert.equal(fitCeiling(zoomLimits(20, 200)), 1.5);
  assert.equal(fitCeiling(zoomLimits(20, 100)), 1);
  assert.equal(fitCeiling(zoomLimits(180, 200)), 1.8);   // the lowest limit is above 150 %: fit stays inside the limits
  assert.equal(fitCeiling(zoomLimits(1, 1)), 0.01);
  try {
    setZoomLimits(limits);
    assert.equal(zoomAt({ x: 0, y: 0, k: 1 }, 0, 0, 100).k, 1.2);
    assert.equal(zoomAt({ x: 0, y: 0, k: 1 }, 0, 0, 0.001).k, 0.5);
    const tiny = [{ id: 'a', x: 0, y: 0, tpl: 'synth', ins: [], outs: [], flags: [] }];
    const huge = Array.from({ length: 200 }, (_, i) => ({ id: 'n' + i, x: i * 400, y: (i % 7) * 300, tpl: 'synth', ins: [], outs: [], flags: [] }));
    assert.equal(fitView(huge, { width: 800, height: 600 }).k, 0.5);
    assert.equal(fitView(tiny, { width: 8000, height: 6000 }).k, 1.2);
  } finally { setZoomLimits(zoomLimits()); }
});
