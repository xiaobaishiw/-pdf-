import test from "node:test";
import assert from "node:assert/strict";
import { clampZoom, createInitialState, editorForDocument, keepRecent, loadState, makeStroke, pagePointFromScreen, remapPageNumbers } from "../src/core.js";

test("zoom is clamped to the iPadOS design range", () => {
  assert.equal(clampZoom(1), 25);
  assert.equal(clampZoom(100), 100);
  assert.equal(clampZoom(1600), 1500);
});

test("screen to page transform supports rotation", () => {
  const rect = { left: 0, top: 0, width: 100, height: 200 };
  assert.deepEqual(pagePointFromScreen({ x: 25, y: 50 }, rect), { x: 0.25, y: 0.25 });
  assert.deepEqual(pagePointFromScreen({ x: 25, y: 50 }, rect, { rotation: 90 }), { x: 0.25, y: 0.75 });
});

test("page operations remap overlay page numbers", () => {
  const items = [{ id: "a", pageNumber: 1 }, { id: "b", pageNumber: 3 }];
  assert.deepEqual(remapPageNumbers(items, 2, 1), [{ id: "a", pageNumber: 1 }, { id: "b", pageNumber: 4 }]);
});

test("recent documents are capped and sorted", () => {
  const items = Array.from({ length: 45 }, (_, index) => ({ id: String(index), openedAt: index }));
  const result = keepRecent(items, 40);
  assert.equal(result.length, 40);
  assert.equal(result[0].id, "44");
  assert.equal(result.at(-1).id, "5");
});

test("stroke keeps page coordinate metadata", () => {
  const stroke = makeStroke({ pageNumber: 4, points: [{ x: 0.2, y: 0.3, pressure: 0.8, timestampMs: 10 }] });
  assert.equal(stroke.pageNumber, 4);
  assert.equal(stroke.points[0].pressure, 0.8);
});

test("old editor state migrates to the new object model", () => {
  const initial = createInitialState();
  const editor = editorForDocument(initial.documents[0]);
  const storage = { getItem: () => JSON.stringify({ ...initial, view: "editor", editor: { ...editor, shapes: undefined, history: undefined, future: undefined } }) };
  const migrated = loadState(storage);
  assert.deepEqual(migrated.editor.shapes, []);
  assert.deepEqual(migrated.editor.history, []);
  assert.deepEqual(migrated.editor.future, []);
});
