"use strict";

const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const { test } = require("node:test");

const root = process.env.PAS_TEST_ROOT || path.resolve(__dirname, "../..");
const clientPath = path.join(root, "src/wwwroot/js/production/workspace.js");
const clientSource = fs.readFileSync(clientPath, "utf8");

class FakeElement {
    constructor(id = "") {
        this.id = id;
        this.children = [];
        this.listeners = {};
        this.dataset = {};
        this.hidden = false;
        this.value = "";
        this.textContent = "";
        this.className = "";
        this.disabled = false;
    }
    append(...items) { this.children.push(...items); }
    replaceChildren(...items) { this.children = [...items]; }
    setAttribute(name, value) { this[name] = value; }
    addEventListener(name, callback) { (this.listeners[name] ||= []).push(callback); }
    async dispatch(name, event = {}) {
        let result;
        for (const callback of this.listeners[name] || []) result = callback(event);
        return await result;
    }
    focus() {}
    reset() { this.value = ""; }
}

const elementIds = [
    "workspace_status", "project_list", "project_count", "project_filter", "project_empty_state",
    "project_detail", "create_project_form", "create_project_button", "edit_project_form",
    "save_project_button", "new_project_name", "new_project_description", "edit_project_button",
    "edit_project_name", "edit_project_description", "cancel_edit_project", "archive_project_button",
    "refresh_projects", "restore_project_button", "detail_status", "detail_name", "detail_description", "metric_scenes",
    "metric_shots", "metric_assets", "metric_generations", "detail_created", "detail_updated",
    "detail_version", "scene_list"
];

function makeProject(id, name, version = 1, status = "Draft") {
    return {
        id, name, description: "Description for " + name, status,
        createdUtc: "2027-01-01T00:00:00Z", updatedUtc: "2027-01-01T00:00:00Z", version,
        sceneCount: 0, shotCount: 0, assetCount: 0, generationCount: 0, canRestore: false
    };
}

function createHarness(initialProjects = []) {
    const nodes = Object.fromEntries(elementIds.map(id => [id, new FakeElement(id)]));
    const projects = new Map(initialProjects.map(project => [project.id, { ...project }]));
    const calls = [];
    let nextId = 100;
    let rejectNextUpdate = false;
    const document = {
        getElementById(id) { return nodes[id] ||= new FakeElement(id); },
        createElement(tag) { const node = new FakeElement(); node.tagName = tag; return node; }
    };
    const window = { confirm: () => true };
    const fetch = async (url, options = {}) => {
        calls.push({ url, options });
        const method = options.method || "GET";
        if (method === "GET" && url === "/api/production/projects")
            return jsonResponse([...projects.values()].sort((a, b) => b.updatedUtc.localeCompare(a.updatedUtc)));
        if (method === "POST" && url === "/api/production/projects") {
            const body = JSON.parse(options.body);
            const created = makeProject(String(nextId++), body.name);
            created.description = body.description;
            projects.set(created.id, created);
            return jsonResponse({ ...created });
        }
        const match = url.match(/^\/api\/production\/projects\/([^/]+)(?:\/(archive|restore))?$/);
        if (!match) return jsonResponse({ message: "Unexpected route: " + url }, 404);
        const [, id, action] = match;
        const project = projects.get(decodeURIComponent(id));
        if (!project) return jsonResponse({ code: "project.not_found" }, 404);
        if (method === "GET") return jsonResponse({ project: { ...project }, scenes: [] });
        if (method === "PUT") {
            if (rejectNextUpdate) {
                rejectNextUpdate = false;
                project.version++;
                return jsonResponse({ code: "project.concurrency_conflict", message: "Reload the project." }, 409);
            }
            if (options.headers?.["If-Match"] !== String(project.version))
                return jsonResponse({ code: "project.concurrency_conflict" }, 409);
            const body = JSON.parse(options.body);
            project.name = body.name;
            project.description = body.description;
            project.version++;
            return jsonResponse({ project: { ...project }, scenes: [] });
        }
        if (method === "POST" && action === "archive") {
            if (options.headers?.["If-Match"] !== String(project.version))
                return jsonResponse({ code: "project.concurrency_conflict" }, 409);
            project.previousStatus = project.status;
            project.status = "Archived";
            project.canRestore = true;
            project.version++;
            return jsonResponse({ project: { ...project }, scenes: [] });
        }
        if (method === "POST" && action === "restore") {
            if (options.headers?.["If-Match"] !== String(project.version))
                return jsonResponse({ code: "project.concurrency_conflict" }, 409);
            project.status = project.previousStatus || "Draft";
            project.canRestore = false;
            project.version++;
            return jsonResponse({ project: { ...project }, scenes: [] });
        }
        return jsonResponse({ message: "Unsupported method." }, 405);
    };
    function jsonResponse(body, status = 200) {
        return { ok: status >= 200 && status < 300, status, json: async () => body };
    }
    vm.runInNewContext(clientSource, { document, window, fetch, console });
    return {
        nodes, projects, calls,
        async ready() { await new Promise(resolve => setImmediate(resolve)); },
        rejectNextUpdate() { rejectNextUpdate = true; }
    };
}

test("creates, selects, edits and archives a project with exact version tokens", async () => {
    const app = createHarness();
    await app.ready();
    app.nodes.new_project_name.value = "Campaign";
    app.nodes.new_project_description.value = "Launch production";
    await app.nodes.create_project_form.dispatch("submit", { preventDefault() {} });

    const project = [...app.projects.values()][0];
    assert.equal(project.name, "Campaign");
    assert.equal(app.nodes.detail_name.textContent, "Campaign");
    await app.nodes.edit_project_button.dispatch("click");
    app.nodes.edit_project_name.value = "Campaign v2";
    app.nodes.edit_project_description.value = "Updated brief";
    await app.nodes.edit_project_form.dispatch("submit", { preventDefault() {} });
    assert.equal(project.name, "Campaign v2");
    assert.equal(project.version, 2);

    await app.nodes.archive_project_button.dispatch("click");
    assert.equal(project.status, "Archived");
    assert.equal(project.version, 3);
    assert.equal(app.nodes.archive_project_button.hidden, true);
    assert(app.calls.some(call => call.options.method === "PUT" && call.options.headers["If-Match"] === "1"));
    assert(app.calls.some(call => call.url.endsWith("/archive") && call.options.headers["If-Match"] === "2"));
    assert.equal(app.nodes.restore_project_button.hidden, false);
    await app.nodes.restore_project_button.dispatch("click");
    assert.equal(project.status, "Draft");
    assert.equal(project.canRestore, false);
    assert.equal(project.version, 4);
    assert(app.calls.some(call => call.url.endsWith("/restore") && call.options.headers["If-Match"] === "3"));
});

test("switches between independent project IDs without retaining the previous detail", async () => {
    const first = makeProject("project-a", "Alpha");
    const second = makeProject("project-b", "Beta");
    const app = createHarness([first, second]);
    await app.ready();

    const cards = app.nodes.project_list.children;
    assert.equal(cards.length, 2);
    await cards.find(card => card.dataset.projectId === "project-b").dispatch("click");
    assert.equal(app.nodes.detail_name.textContent, "Beta");
    await app.nodes.project_list.children.find(card => card.dataset.projectId === "project-a").dispatch("click");
    assert.equal(app.nodes.detail_name.textContent, "Alpha");
    assert(app.calls.some(call => call.url.endsWith("/project-a")));
    assert(app.calls.some(call => call.url.endsWith("/project-b")));
});

test("refreshes the selected aggregate after an optimistic concurrency conflict", async () => {
    const app = createHarness([makeProject("project-a", "Alpha", 2)]);
    await app.ready();
    await app.nodes.project_list.children[0].dispatch("click");
    app.rejectNextUpdate();
    await app.nodes.edit_project_button.dispatch("click");
    app.nodes.edit_project_name.value = "Stale edit";
    app.nodes.edit_project_description.value = "Conflict";
    await app.nodes.edit_project_form.dispatch("submit", { preventDefault() {} });
    assert.equal(app.nodes.detail_version.textContent, "Version 3");
    assert.match(app.nodes.workspace_status.textContent, /Reload the project/);
});

test("renders untrusted project names as text rather than HTML", async () => {
    const app = createHarness([makeProject("project-x", "<img src=x onerror=alert(1)>")]);
    await app.ready();
    assert.equal(app.nodes.project_list.children[0].children[0].children[0].textContent, "<img src=x onerror=alert(1)>");
    assert.equal(app.nodes.project_list.children[0].children[0].children[0].innerHTML, undefined);
});
