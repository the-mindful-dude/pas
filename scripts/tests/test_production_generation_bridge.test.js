"use strict";
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const { test } = require("node:test");

const root = process.env.PAS_TEST_ROOT || path.resolve(__dirname, "../..");
const bridgeSource = fs.readFileSync(path.join(root, "src/wwwroot/js/production/generation-bridge.js"), "utf8");
const paramsSource = fs.readFileSync(path.join(root, "src/wwwroot/js/genpage/gentab/params.js"), "utf8");
const getGenInputSource = paramsSource.slice(
    paramsSource.indexOf("function getGenInput("),
    paramsSource.indexOf("\nfunction refreshParameterValues(", paramsSource.indexOf("function getGenInput("))
);
assert.ok(getGenInputSource.startsWith("function getGenInput("), "the real generator payload builder must be present");

class Node {
    constructor(tag = "div") {
        Object.assign(this, { tagName: tag, children: [], listeners: {}, attributes: {}, textContent: "",
            value: "", href: "", className: "", removed: false, events: [] });
    }
    append(...nodes) { this.children.push(...nodes); }
    prepend(node) { this.children.unshift(node); }
    setAttribute(key, value) { this.attributes[key] = value; }
    addEventListener(name, callback) { this.listeners[name] = callback; }
    dispatchEvent(event) { this.events.push(event.type); }
    remove() { this.removed = true; }
}

function run(context) {
    const nodes = {
        alt_prompt_textbox: new Node("textarea"),
        alt_negativeprompt_textbox: new Node("textarea"),
        alt_prompt_region: new Node()
    };
    const values = new Map();
    if (context) values.set("pas.production.generation-context", JSON.stringify(context));
    const callbacks = [];
    const windowState = { location: { origin: "https://pas.local" }, PASProductionGenerationContext: null };
    const sandbox = {
        document: { getElementById: id => nodes[id] || null, createElement: tag => new Node(tag) },
        sessionStorage: { getItem: key => values.get(key) ?? null, removeItem: key => values.delete(key) },
        sessionReadyCallbacks: callbacks,
        window: windowState,
        URL,
        Event: class { constructor(type, options) { this.type = type; this.bubbles = options?.bubbles ?? false; } },
        gen_param_types: [],
        imageEditor: { active: false },
        currentPresets: [],
        getRequiredElementById: () => new Node(),
        addPromptMediaToInput: () => {}
    };
    vm.runInNewContext(bridgeSource, sandbox);
    callbacks.forEach(callback => callback());
    const getGenInput = vm.runInNewContext(getGenInputSource + "\ngetGenInput", sandbox);
    return { nodes, values, window: windowState, getGenInput };
}

test("shot handoff is included by the actual generator payload builder", () => {
    const result = run({ projectId: "p1", sceneId: "s1", shotId: "h1", shotName: "Hero",
        projectName: "Film", sceneName: "Opening", prompt: "sunrise", negativePrompt: "blur" });
    assert.equal(result.nodes.alt_prompt_textbox.value, "sunrise");
    const payload = result.getGenInput();
    assert.equal(payload.extra_metadata.pas_production_project_id, "p1");
    assert.equal(payload.extra_metadata.pas_production_scene_id, "s1");
    assert.equal(payload.extra_metadata.pas_production_shot_id, "h1");
    assert.equal(result.nodes.alt_prompt_region.children[0].children[0].children[1].textContent, "Hero");
});

test("clearing the shot banner removes production IDs from subsequent requests", () => {
    const result = run({ projectId: "p", sceneId: "s", shotId: "h", creativeBrief: "brief" });
    const banner = result.nodes.alt_prompt_region.children[0];
    banner.children[1].children[1].listeners.click();
    assert.equal(banner.removed, true);
    assert.equal(result.window.PASProductionGenerationContext, null);
    assert.equal(Object.keys(result.getGenInput().extra_metadata).length, 0);
});

test("ordinary generation requests have no production metadata", () => {
    const result = run(null);
    assert.equal(result.nodes.alt_prompt_region.children.length, 0);
    assert.deepEqual(result.getGenInput().extra_metadata, {});
});

test("incomplete handoff is ignored without changing prompt fields", () => {
    const result = run({ projectId: "p", sceneId: "s", prompt: "must not apply" });
    assert.equal(result.nodes.alt_prompt_textbox.value, "");
    assert.equal(result.window.PASProductionGenerationContext, null);
});
