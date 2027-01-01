"use strict";

const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const { test } = require("node:test");

const root = process.env.PAS_TEST_ROOT || path.resolve(__dirname, "../..");
const source = fs.readFileSync(path.join(root, "src/wwwroot/js/production/generation-bridge.js"), "utf8");

class Node {
    constructor(tag = "div") {
        this.tagName = tag;
        this.children = [];
        this.listeners = {};
        this.attributes = {};
        this.textContent = "";
        this.value = "";
        this.href = "";
        this.className = "";
        this.removed = false;
        this.events = [];
    }
    append(...nodes) { this.children.push(...nodes); }
    prepend(node) { this.children.unshift(node); }
    setAttribute(name, value) { this.attributes[name] = value; }
    addEventListener(name, callback) { this.listeners[name] = callback; }
    dispatchEvent(event) { this.events.push(event.type); }
    remove() { this.removed = true; }
}

function runBridge(context) {
    const nodes = {
        alt_prompt_textbox: new Node("textarea"),
        alt_negativeprompt_textbox: new Node("textarea"),
        alt_prompt_region: new Node("div")
    };
    const values = new Map();
    if (context) values.set("pas.production.generation-context", JSON.stringify(context));
    const sessionStorage = {
        getItem: key => values.get(key) ?? null,
        removeItem: key => values.delete(key)
    };
    const document = {
        getElementById: id => nodes[id] || null,
        createElement: tag => new Node(tag)
    };
    const callbacks = [];
    vm.runInNewContext(source, {
        document,
        sessionStorage,
        sessionReadyCallbacks: callbacks,
        window: { location: { origin: "https://pas.local" } },
        URL,
        Event: class { constructor(type, options) { this.type = type; this.bubbles = options?.bubbles ?? false; } }
    });
    for (const callback of callbacks) callback();
    return { nodes, values };
}

test("prefills both prompt fields, consumes the one-shot payload and builds a stable return link", () => {
    const result = runBridge({
        projectId: "project-1", projectName: "Feature", sceneId: "scene-2", sceneName: "Opening",
        shotId: "shot-3", shotName: "Hero reveal", prompt: "cinematic sunrise", negativePrompt: "blur"
    });
    assert.equal(result.nodes.alt_prompt_textbox.value, "cinematic sunrise");
    assert.equal(result.nodes.alt_negativeprompt_textbox.value, "blur");
    assert.deepEqual(result.nodes.alt_prompt_textbox.events, ["input"]);
    assert.equal(result.values.has("pas.production.generation-context"), false);
    const banner = result.nodes.alt_prompt_region.children[0];
    assert.equal(banner.className, "production-generation-context");
    assert.equal(banner.children[0].children[1].textContent, "Hero reveal");
    assert.equal(banner.children[1].children[0].href, "/Production?projectId=project-1&sceneId=scene-2&shotId=shot-3");
});

test("uses the creative brief when no positive prompt exists and clears only the context banner", () => {
    const result = runBridge({
        projectId: "p", sceneId: "s", shotId: "h", creativeBrief: "A quiet establishing frame"
    });
    assert.equal(result.nodes.alt_prompt_textbox.value, "A quiet establishing frame");
    assert.equal(result.nodes.alt_negativeprompt_textbox.value, "");
    const banner = result.nodes.alt_prompt_region.children[0];
    banner.children[1].children[1].listeners.click();
    assert.equal(banner.removed, true);
    assert.equal(result.nodes.alt_prompt_textbox.value, "A quiet establishing frame");
});

test("does nothing when no production handoff is present", () => {
    const result = runBridge(null);
    assert.equal(result.nodes.alt_prompt_textbox.value, "");
    assert.equal(result.nodes.alt_prompt_region.children.length, 0);
});

test("rejects incomplete handoff identities without altering generation inputs", () => {
    const result = runBridge({ projectId: "p", sceneId: "s", prompt: "must not be applied" });
    assert.equal(result.nodes.alt_prompt_textbox.value, "");
    assert.equal(result.nodes.alt_prompt_region.children.length, 0);
});
