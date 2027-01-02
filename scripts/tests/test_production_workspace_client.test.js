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
        this.style = {};
        this.disabled = false;
        this.classList = { add: name => { this.className = (this.className + " " + name).trim(); }, remove: name => { this.className = this.className.split(" ").filter(item => item !== name).join(" "); } };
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
    click() { this.wasClicked = true; }
    reset() { this.value = ""; }
    querySelectorAll() { return []; }
}

const elementIds = [
    "workspace_status", "project_list", "project_count", "project_filter", "project_empty_state", "production_import_input", "export_project_button",
    "project_detail", "create_project_form", "create_project_button", "edit_project_form",
    "save_project_button", "new_project_name", "new_project_description", "edit_project_button",
    "edit_project_name", "edit_project_description", "cancel_edit_project", "archive_project_button",
    "refresh_projects", "restore_project_button", "detail_status", "detail_name", "detail_description", "metric_scenes",
    "metric_shots", "metric_assets", "metric_generations", "detail_created", "detail_updated",
    "detail_version", "scene_list", "scene_count", "create_scene_form", "new_scene_name", "create_scene_button",
    "scene_workspace", "scene_placeholder", "scene_position", "selected_scene_name", "selected_scene_description",
    "archive_scene_button", "edit_scene_form", "edit_scene_name", "edit_scene_description", "cancel_edit_scene",
    "edit_scene_button", "create_shot_form", "new_shot_name", "create_shot_button", "shot_list", "edit_shot_form",
    "shot_editor_title", "shot_editor_status", "edit_shot_name", "edit_shot_brief", "edit_shot_prompt",
    "edit_shot_negative_prompt", "edit_shot_duration", "save_shot_button", "generate_shot_button",
    "generation_history_list", "generation_history_count", "generation_history_search", "generation_history_status",
    "generation_history_scene", "generation_history_shot", "generation_history_load_more", "asset_library_list", "asset_library_count", "asset_upload_input", "asset_upload_hint", "asset_filter", "verify_asset_integrity", "asset_integrity_hint"
];

function makeProject(id, name, version = 1, status = "Draft") {
    return {
        id, name, description: "Description for " + name, status, generationJobs: [],
        createdUtc: "2027-01-01T00:00:00Z", updatedUtc: "2027-01-01T00:00:00Z", version,
        sceneCount: 0, shotCount: 0, assetCount: 0, generationCount: 0, canRestore: false, assets: []
    };
}

function createHarness(initialProjects = []) {
    const nodes = Object.fromEntries(elementIds.map(id => [id, new FakeElement(id)]));
    const projects = new Map(initialProjects.map(project => [project.id, { ...project }]));
    const scenes = new Map(initialProjects.map(project => [project.id, structuredClone(project.scenes || [])]));
    const calls = [];
    const createdElements = [];
    let nextId = 100;
    let rejectNextUpdate = false;
    const document = {
        getElementById(id) { return nodes[id] ||= new FakeElement(id); },
        createElement(tag) { const node = new FakeElement(); node.tagName = tag; createdElements.push(node); return node; }
    };
    const sessionValues = new Map();
    const navigation = [];
    const window = { confirm: () => true, location: { assign: url => navigation.push(url) } };
    const sessionStorage = {
        getItem: key => sessionValues.get(key) ?? null,
        setItem: (key, value) => sessionValues.set(key, String(value)),
        removeItem: key => sessionValues.delete(key)
    };
    const fetch = async (url, options = {}) => {
        calls.push({ url, options });
        const method = options.method || "GET";
        if (method === "GET" && url === "/api/production/projects")
            return jsonResponse([...projects.values()].sort((a, b) => b.updatedUtc.localeCompare(a.updatedUtc)));
        if (method === "POST" && url === "/api/production/projects/import") {
            const imported = makeProject("imported-project", "Imported production");
            projects.set(imported.id, imported);
            scenes.set(imported.id, []);
            return jsonResponse({ ...imported });
        }
        if (method === "GET" && url.endsWith("/export")) {
            return { ok: true, status: 200, blob: async () => ({ archive: true }) };
        }
        if (method === "POST" && url === "/api/production/projects") {
            const body = JSON.parse(options.body);
            const created = makeProject(String(nextId++), body.name);
            created.description = body.description;
            projects.set(created.id, created);
            scenes.set(created.id, []);
            return jsonResponse({ ...created });
        }
        const parsedUrl = new URL(url, "http://localhost");
        const parts = parsedUrl.pathname.replace("/api/production/projects/", "").split("/").map(decodeURIComponent);
        const [id, resource, resourceId, child, childId, action] = parts;
        const project = projects.get(id);
        if (!project) return jsonResponse({ code: "project.not_found" }, 404);
        if (method === "DELETE" && resource === "scenes" && child === "shots" && action === "assets") {
            if (options.headers?.["If-Match"] !== String(project.version))
                return jsonResponse({ code: "project.concurrency_conflict" }, 409);
            const scene = scenes.get(id).find(item => item.id === resourceId);
            const shot = scene?.shots.find(item => item.id === childId);
            const assetId = parts[6];
            if (!shot) return jsonResponse({ code: "shot.not_found" }, 404);
            shot.assets = (shot.assets || []).filter(link => !(link.assetId === assetId && link.usage === parsedUrl.searchParams.get("usage")));
            project.version++;
            return jsonResponse({ detached: assetId, projectVersion: project.version });
        }
        if (method === "DELETE" && resource === "assets" && resourceId) {
            if (options.headers?.["If-Match"] !== String(project.version))
                return jsonResponse({ code: "project.concurrency_conflict", message: "Project version changed." }, 409);
            project.assets = (project.assets || []).filter(asset => asset.id !== resourceId);
            project.assetCount = project.assets.length;
            project.version++;
            return jsonResponse({ removed: resourceId, cleanupDeferred: false });
        }
        if (method === "GET" && resource === "assets" && resourceId === "integrity") {
            return jsonResponse({
                projectId: id, projectVersion: project.version, checkedUtc: "2027-01-02T00:00:00Z",
                total: 1, healthy: 0, missing: 1, unreadable: 0, invalidFormat: 0, hashMismatch: 0, metadataMismatch: 0,
                assets: [{ assetId: "asset-health", fileName: "hero.png", mediaKind: "Image", status: "Missing",
                    actualLength: null, actualMediaType: null, actualSha256: null, detail: "The registered media file is missing." }]
            });
        }
        if (method === "GET" && resource === "generation-jobs") {
            const all = project.generationJobs || [];
            const query = parsedUrl.searchParams;
            const search = (query.get("search") || "").toLocaleLowerCase();
            const filtered = all.filter(job =>
                (!query.get("status") || job.status === query.get("status")) &&
                (!query.get("sceneId") || job.sceneId === query.get("sceneId")) &&
                (!query.get("shotId") || job.shotId === query.get("shotId")) &&
                (!search || [job.engineKey, job.prompt, job.negativePrompt, job.dispatchReference, job.errorCode, job.errorMessage].join(" ").toLocaleLowerCase().includes(search)));
            const offset = Number(query.get("offset") || 0);
            const limit = Number(query.get("limit") || 25);
            return jsonResponse({ projectId: id, projectVersion: project.version, total: filtered.length,
                offset, limit, jobs: filtered.slice(offset, offset + limit) });
        }
        if (method === "GET" && parts.length === 1) return jsonResponse({ project: { ...project }, scenes: structuredClone(scenes.get(id) || []), assets: structuredClone(project.assets || []), generationJobs: structuredClone(project.generationJobs || []) });
        if (method === "PUT" && parts.length === 1) {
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
        if (resource === "scenes" && method === "POST" && parts.length === 2) {
            if (options.headers?.["If-Match"] !== String(project.version)) return jsonResponse({ code: "project.concurrency_conflict" }, 409);
            const body = JSON.parse(options.body);
            const scene = { id: String(nextId++), name: body.name, description: "", order: scenes.get(id).length, status: "Planned", shots: [] };
            scenes.get(id).push(scene); project.version++; project.sceneCount = scenes.get(id).length;
            return jsonResponse({ project: { ...project }, scenes: structuredClone(scenes.get(id)) });
        }
        if (resource === "scenes" && resourceId && method === "PUT" && parts.length === 3) {
            if (options.headers?.["If-Match"] !== String(project.version)) return jsonResponse({ code: "project.concurrency_conflict" }, 409);
            const scene = scenes.get(id).find(item => item.id === resourceId);
            if (!scene) return jsonResponse({ code: "scene.not_found" }, 404);
            const body = JSON.parse(options.body); scene.name = body.name; scene.description = body.description; project.version++;
            return jsonResponse({ project: { ...project }, scenes: structuredClone(scenes.get(id)) });
        }
        if (resource === "scenes" && resourceId && child === "move" && method === "POST") {
            if (options.headers?.["If-Match"] !== String(project.version)) return jsonResponse({ code: "project.concurrency_conflict" }, 409);
            const body = JSON.parse(options.body); const list = scenes.get(id); const at = list.findIndex(item => item.id === resourceId);
            const item = list.splice(at, 1)[0]; list.splice(body.order, 0, item); list.forEach((value, index) => value.order = index); project.version++;
            return jsonResponse({ project: { ...project }, scenes: structuredClone(list) });
        }
        if (resource === "scenes" && resourceId && child === "archive" && method === "POST") {
            if (options.headers?.["If-Match"] !== String(project.version)) return jsonResponse({ code: "project.concurrency_conflict" }, 409);
            const scene = scenes.get(id).find(item => item.id === resourceId); scene.status = "Archived"; scene.shots.forEach(shot => shot.status = "Archived"); project.version++;
            return jsonResponse({ project: { ...project }, scenes: structuredClone(scenes.get(id)) });
        }
        if (resource === "scenes" && resourceId && child === "shots" && method === "POST" && parts.length === 4) {
            if (options.headers?.["If-Match"] !== String(project.version)) return jsonResponse({ code: "project.concurrency_conflict" }, 409);
            const body = JSON.parse(options.body); const scene = scenes.get(id).find(item => item.id === resourceId);
            const shot = { id: String(nextId++), name: body.name, creativeBrief: "", prompt: "", negativePrompt: "", durationMilliseconds: null, order: scene.shots.length, status: "Planned" };
            scene.shots.push(shot); project.version++; project.shotCount = scenes.get(id).reduce((sum, item) => sum + item.shots.length, 0);
            return jsonResponse({ project: { ...project }, scenes: structuredClone(scenes.get(id)) });
        }
        if (resource === "scenes" && resourceId && child === "shots" && childId && method === "PUT") {
            if (options.headers?.["If-Match"] !== String(project.version)) return jsonResponse({ code: "project.concurrency_conflict" }, 409);
            const scene = scenes.get(id).find(item => item.id === resourceId); const shot = scene.shots.find(item => item.id === childId);
            const body = JSON.parse(options.body); Object.assign(shot, { name: body.name, creativeBrief: body.creativeBrief, prompt: body.prompt, negativePrompt: body.negativePrompt });
            if (body.clearDuration || body.durationMilliseconds !== null) shot.durationMilliseconds = body.durationMilliseconds;
            project.version++; return jsonResponse({ project: { ...project }, scenes: structuredClone(scenes.get(id)) });
        }
        if (resource === "scenes" && resourceId && child === "shots" && childId && action === "move" && method === "POST") {
            if (options.headers?.["If-Match"] !== String(project.version)) return jsonResponse({ code: "project.concurrency_conflict" }, 409);
            const scene = scenes.get(id).find(item => item.id === resourceId); const body = JSON.parse(options.body); const at = scene.shots.findIndex(item => item.id === childId);
            const item = scene.shots.splice(at, 1)[0]; scene.shots.splice(body.order, 0, item); scene.shots.forEach((value, index) => value.order = index); project.version++;
            return jsonResponse({ project: { ...project }, scenes: structuredClone(scenes.get(id)) });
        }
        if (resource === "scenes" && resourceId && child === "shots" && childId && action === "archive" && method === "POST") {
            if (options.headers?.["If-Match"] !== String(project.version)) return jsonResponse({ code: "project.concurrency_conflict" }, 409);
            const scene = scenes.get(id).find(item => item.id === resourceId); scene.shots.find(item => item.id === childId).status = "Archived"; project.version++;
            return jsonResponse({ project: { ...project }, scenes: structuredClone(scenes.get(id)) });
        }
        if (method === "POST" && resource === "archive") {
            if (options.headers?.["If-Match"] !== String(project.version))
                return jsonResponse({ code: "project.concurrency_conflict" }, 409);
            project.previousStatus = project.status;
            project.status = "Archived";
            project.canRestore = true;
            project.version++;
            return jsonResponse({ project: { ...project }, scenes: [] });
        }
        if (method === "POST" && resource === "restore") {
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
    vm.runInNewContext(clientSource, { document, window, fetch, console, structuredClone, sessionStorage, URL, URLSearchParams, setTimeout, clearTimeout });
    return {
        nodes, projects, scenes, calls, createdElements, sessionValues, navigation,
        async ready() { await new Promise(resolve => setImmediate(resolve)); },
        rejectNextUpdate() { rejectNextUpdate = true; }
    };
}

test("asset library exposes shot references and detaches without deleting the asset", async () => {
    const project = makeProject("referenced-project", "Referenced asset project", 6);
    project.assets = [{
        id: "asset-ref", fileName: "reference.png", mediaKind: "Image", origin: "Imported",
        mediaType: "image/png", sha256: "b".repeat(64), sourceGenerationJobId: null,
        createdUtc: "2027-01-01T00:00:00Z", contentUrl: "/asset-ref"
    }];
    project.scenes = [{
        id: "scene-ref", name: "Opening", shots: [{
            id: "shot-ref", name: "Establishing", assets: [{ assetId: "asset-ref", usage: "Reference", order: 0 }]
        }]
    }];
    const app = createHarness([project]);
    await app.ready();
    const card = app.nodes.asset_library_list.children[0];
    const body = card.children[1];
    const referenceRow = body.children.find(child => child.className === "production-asset-reference");
    assert(referenceRow);
    const actions = body.children[body.children.length - 1];
    assert.equal(actions.children[2].disabled, true, "referenced media cannot be removed directly");
    await referenceRow.children[1].dispatch("click");
    assert.equal(app.projects.get("referenced-project").version, 7);
    assert.equal(app.projects.get("referenced-project").assets.length, 1);
    assert.equal(app.scenes.get("referenced-project")[0].shots[0].assets.length, 0);
    const detachCall = app.calls.find(call => call.options.method === "DELETE" && call.url.includes("/scenes/scene-ref/"));
    assert(detachCall.url.endsWith("?usage=Reference"));
    assert.equal(detachCall.options.headers["If-Match"], "6");
    assert.match(app.nodes.workspace_status.textContent, /asset remains in the project library/i);
});

test("asset library marks duplicate content and removes an unreferenced asset with the project version", async () => {
    const project = makeProject("asset-project", "Asset project", 4);
    project.assets = [
        { id: "asset-a", fileName: "first.png", mediaKind: "Image", origin: "Imported", mediaType: "image/png",
            sha256: "a".repeat(64), sourceGenerationJobId: null, createdUtc: "2027-01-01T00:00:00Z",
            contentUrl: "/asset-a" },
        { id: "asset-b", fileName: "second.png", mediaKind: "Image", origin: "Imported", mediaType: "image/png",
            sha256: "a".repeat(64), sourceGenerationJobId: null, createdUtc: "2027-01-02T00:00:00Z",
            contentUrl: "/asset-b" }
    ];
    project.assetCount = 2;
    const app = createHarness([project]);
    await app.ready();
    const cards = app.nodes.asset_library_list.children;
    assert.equal(cards.length, 2);
    assert(cards.every(card => card.children[1].children.some(child => child.textContent === "Duplicate content")));
    const firstBody = cards[0].children[1];
    const actions = firstBody.children[firstBody.children.length - 1];
    const removeButton = actions.children[2];
    await removeButton.dispatch("click");
    assert.equal(app.projects.get("asset-project").assets.length, 1);
    const deletion = app.calls.find(call => call.options.method === "DELETE");
    assert.equal(deletion.options.headers["If-Match"], "4");
    assert.equal(deletion.url, "/api/production/projects/asset-project/assets/asset-a");
    assert.match(app.nodes.workspace_status.textContent, /Asset removed/);
});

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
    await app.nodes.back_to_projects.dispatch("click");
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

test("filters generation history by prompt text and lifecycle status", async () => {
    const project = makeProject("project-history", "History production");
    project.generationJobs = [
        { id: "job-a", engineKey: "comfyui", prompt: "cinematic sunrise", negativePrompt: "blur",
            dispatchReference: "task-1", errorCode: "", errorMessage: "", status: "Succeeded", progress: 100,
            outputAssetIds: ["asset-1"], sceneId: "scene-a", shotId: "shot-a", createdUtc: "2027-01-02T00:00:00Z" },
        { id: "job-b", engineKey: "comfyui", prompt: "night city", negativePrompt: "noise",
            dispatchReference: "task-2", errorCode: "backend.timeout", errorMessage: "Backend timed out",
            status: "Failed", progress: 35, outputAssetIds: [], sceneId: "scene-b", shotId: "shot-b",
            createdUtc: "2027-01-01T00:00:00Z" }
    ];
    const app = createHarness([project]);
    await app.ready();
    await app.nodes.project_list.children[0].dispatch("click");

    assert.equal(app.nodes.generation_history_list.children.length, 2);
    app.nodes.generation_history_search.value = "sunrise";
    await app.nodes.generation_history_search.dispatch("input");
    await new Promise(resolve => setTimeout(resolve, 300));
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(app.nodes.generation_history_list.children.length, 1);
    assert.match(app.nodes.generation_history_list.children[0].children[0].children[0].textContent, /comfyui/);
    assert.equal(app.nodes.generation_history_count.textContent, "1 job");

    app.nodes.generation_history_search.value = "";
    app.nodes.generation_history_status.value = "Failed";
    await app.nodes.generation_history_status.dispatch("change");
    assert.equal(app.nodes.generation_history_list.children.length, 1);
    assert.match(app.nodes.generation_history_list.children[0].children[3].textContent, /Backend timed out/);
    assert.equal(app.nodes.generation_history_count.textContent, "1 of 2 jobs");
});

test("filters generation history by originating scene and shot", async () => {
    const project = makeProject("project-scoped-history", "Scene history");
    project.generationJobs = [
        { id: "job-scene-a", engineKey: "comfyui", prompt: "wide shot", negativePrompt: "",
            dispatchReference: "", errorCode: "", errorMessage: "", status: "Succeeded", progress: 100,
            outputAssetIds: ["asset-a"], sceneId: "scene-a", shotId: "shot-a", createdUtc: "2027-01-02T00:00:00Z" },
        { id: "job-scene-b", engineKey: "comfyui", prompt: "close up", negativePrompt: "",
            dispatchReference: "", errorCode: "", errorMessage: "", status: "Succeeded", progress: 100,
            outputAssetIds: ["asset-b"], sceneId: "scene-b", shotId: "shot-b", createdUtc: "2027-01-01T00:00:00Z" }
    ];
    const app = createHarness([project]);
    app.scenes.set(project.id, [
        { id: "scene-a", name: "Opening", description: "", order: 0, status: "Planned",
            shots: [{ id: "shot-a", name: "Wide shot", order: 0, status: "Planned" }] },
        { id: "scene-b", name: "Finale", description: "", order: 1, status: "Planned",
            shots: [{ id: "shot-b", name: "Close-up", order: 0, status: "Planned" }] }
    ]);
    await app.ready();
    await app.nodes.project_list.children[0].dispatch("click");

    app.nodes.generation_history_scene.value = "scene-a";
    await app.nodes.generation_history_scene.dispatch("change");
    assert.equal(app.nodes.generation_history_list.children.length, 1);
    assert.equal(app.nodes.generation_history_count.textContent, "1 of 2 jobs");
    assert.equal(app.nodes.generation_history_shot.children.length, 2);
    assert.equal(app.nodes.generation_history_shot.children[1].textContent, "Wide shot");

    app.nodes.generation_history_shot.value = "shot-a";
    await app.nodes.generation_history_shot.dispatch("change");
    assert.equal(app.nodes.generation_history_list.children.length, 1);
    app.nodes.generation_history_scene.value = "scene-b";
    await app.nodes.generation_history_scene.dispatch("change");
    assert.equal(app.nodes.generation_history_shot.value, "");
    assert.equal(app.nodes.generation_history_list.children.length, 1);
});

test("loads generation history through the bounded project endpoint and requests later pages", async () => {
    const project = makeProject("history-project", "History");
    project.generationJobs = Array.from({ length: 31 }, (_, index) => ({
        id: "job-" + index, engineKey: "comfy", prompt: "frame " + index, negativePrompt: "",
        sceneId: null, shotId: null, status: index === 0 ? "Failed" : "Succeeded", progress: 100,
        createdUtc: "2027-01-01T00:00:00Z", outputAssetIds: [], dispatchReference: "", errorCode: "", errorMessage: ""
    }));
    project.generationCount = project.generationJobs.length;
    const app = createHarness([project]);
    await app.ready();
    await app.nodes.project_list.children[0].dispatch("click");
    await new Promise(resolve => setImmediate(resolve));
    const historyCalls = app.calls.filter(call => call.url.includes("/generation-jobs?"));
    assert.equal(historyCalls.length, 1);
    assert.match(historyCalls[0].url, /limit=25/);
    assert.equal(app.nodes.generation_history_list.children.length, 25);
    assert.equal(app.nodes.generation_history_count.textContent, "31 jobs");
    assert.equal(app.nodes.generation_history_load_more.hidden, false);
    await app.nodes.generation_history_load_more.dispatch("click");
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(app.nodes.generation_history_list.children.length, 31);
    assert.equal(app.nodes.generation_history_load_more.hidden, true);
    assert(app.calls.some(call => call.url.includes("offset=25")));
});

test("renders untrusted project names as text rather than HTML", async () => {
    const app = createHarness([makeProject("project-x", "<img src=x onerror=alert(1)>")]);
    await app.ready();
    assert.equal(app.nodes.project_list.children[0].children[0].children[0].textContent, "<img src=x onerror=alert(1)>");
    assert.equal(app.nodes.project_list.children[0].children[0].children[0].innerHTML, undefined);
});


test("creates scenes and shots, edits creative details, reorders and archives without leaving the project", async () => {
    const app = createHarness();
    await app.ready();
    app.nodes.new_project_name.value = "Feature film";
    await app.nodes.create_project_form.dispatch("submit", { preventDefault() {} });
    const project = [...app.projects.values()][0];

    app.nodes.new_scene_name.value = "Opening";
    await app.nodes.create_scene_form.dispatch("submit", { preventDefault() {} });
    const scene = app.scenes.get(project.id)[0];
    assert.equal(app.nodes.selected_scene_name.textContent, "Opening");
    app.nodes.new_scene_name.value = "Finale";
    await app.nodes.create_scene_form.dispatch("submit", { preventDefault() {} });
    assert.equal(app.scenes.get(project.id).length, 2);
    await app.nodes.scene_list.children[0].children[1].children[1].dispatch("click");
    assert.equal(app.scenes.get(project.id)[1].name, "Opening");

    await app.nodes.scene_list.children[1].children[0].dispatch("click");
    await app.nodes.edit_scene_button.dispatch("click");
    app.nodes.edit_scene_name.value = "Opening sequence";
    app.nodes.edit_scene_description.value = "Exterior at sunrise.";
    await app.nodes.edit_scene_form.dispatch("submit", { preventDefault() {} });
    assert.equal(scene.name, "Opening sequence");
    assert.equal(scene.description, "Exterior at sunrise.");

    app.nodes.new_shot_name.value = "Establishing shot";
    await app.nodes.create_shot_form.dispatch("submit", { preventDefault() {} });
    app.nodes.new_shot_name.value = "Close-up";
    await app.nodes.create_shot_form.dispatch("submit", { preventDefault() {} });
    assert.equal(scene.shots.length, 2);

    await app.nodes.shot_list.children[0].children[0].dispatch("click");
    app.nodes.edit_shot_name.value = "Wide exterior";
    app.nodes.edit_shot_brief.value = "Reveal the location at sunrise.";
    app.nodes.edit_shot_prompt.value = "cinematic sunrise wide shot";
    app.nodes.edit_shot_negative_prompt.value = "text, artifacts";
    app.nodes.edit_shot_duration.value = "8000";
    await app.nodes.edit_shot_form.dispatch("submit", { preventDefault() {} });
    assert.equal(scene.shots[0].name, "Wide exterior");
    assert.equal(scene.shots[0].durationMilliseconds, 8000);
    assert.equal(scene.shots[0].creativeBrief, "Reveal the location at sunrise.");

    const down = app.nodes.shot_list.children[0].children[1].children[1];
    await down.dispatch("click");
    assert.equal(scene.shots[1].name, "Wide exterior");
    assert.equal(scene.shots[1].order, 1);

    const archive = app.nodes.shot_list.children[1].children[1].children[2];
    await archive.dispatch("click");
    assert.equal(scene.shots[1].status, "Archived");
    assert(app.calls.some(call => call.url.includes("/scenes/") && call.url.endsWith("/archive")));
    await app.nodes.archive_scene_button.dispatch("click");
    assert.equal(scene.status, "Archived");
    assert.equal(scene.shots[0].status, "Archived");
    assert(app.calls.some(call => call.url.endsWith("/move") && call.url.includes("/scenes/")));
    assert(app.calls.filter(call => call.options.headers?.["If-Match"]).length >= 9);
});



test("exports the selected production through a browser-streamed archive download", async () => {
    const app = createHarness([makeProject("project-export", "Export campaign")]);
    await app.ready();
    await app.nodes.project_list.children[0].dispatch("click");
    await app.nodes.export_project_button.dispatch("click");
    const link = app.createdElements.find(item => item.tagName === "a");
    assert(link);
    assert.equal(link.href, "/api/production/projects/project-export/export");
    assert.equal(link.download, "Export-campaign.pasprod");
    assert.equal(link.wasClicked, true);
    assert.match(app.nodes.workspace_status.textContent, /download requested/);
});

test("imports a production archive and opens the restored project", async () => {
    const app = createHarness();
    await app.ready();
    app.nodes.production_import_input.value = "campaign.pasprod";
    await app.nodes.production_import_input.dispatch("change", { target: { files: [{ name: "campaign.pasprod" }] } });
    assert(app.calls.some(item => item.url === "/api/production/projects/import" && item.options.method === "POST"));
    assert.equal(app.nodes.detail_name.textContent, "Imported production");
    assert.match(app.nodes.workspace_status.textContent, /Production imported/);
    assert.equal(app.nodes.production_import_input.value, "");
});

test("renders project-owned media previews and filters the asset library", async () => {
    const project = makeProject("project-media", "Media production");
    project.assetCount = 2;
    project.assets = [
        { id: "asset-image", fileName: "hero-frame.png", mediaKind: "Image", origin: "Imported",
            mediaType: "image/png", createdUtc: "2027-01-01T00:00:00Z", contentUrl: "/media/hero.png" },
        { id: "asset-video", fileName: "final-cut.mp4", mediaKind: "Video", origin: "Generated",
            mediaType: "video/mp4", createdUtc: "2027-01-01T00:00:00Z", contentUrl: "/media/final.mp4" }
    ];
    const app = createHarness([project]);
    await app.ready();
    await app.nodes.project_list.children[0].dispatch("click");

    assert.equal(app.nodes.asset_library_count.textContent, "2 assets");
    assert.equal(app.nodes.asset_library_list.children.length, 2);
    assert.equal(app.nodes.asset_library_list.children[0].children[0].children[0].src, "/media/hero.png");
    assert.equal(app.nodes.asset_library_list.children[1].children[0].children[0].controls, true);
    app.nodes.asset_filter.value = "final";
    await app.nodes.asset_filter.dispatch("input");
    assert.equal(app.nodes.asset_library_list.children.length, 1);
    assert.equal(app.nodes.asset_library_list.children[0].children[1].children[0].textContent, "final-cut.mp4");
});

test("hands the selected shot prompts to the existing generator and preserves return identity", async () => {
    const app = createHarness();
    await app.ready();
    app.nodes.new_project_name.value = "Campaign";
    await app.nodes.create_project_form.dispatch("submit", { preventDefault() {} });
    const project = [...app.projects.values()][0];
    app.nodes.new_scene_name.value = "Opening";
    await app.nodes.create_scene_form.dispatch("submit", { preventDefault() {} });
    app.nodes.new_shot_name.value = "Hero reveal";
    await app.nodes.create_shot_form.dispatch("submit", { preventDefault() {} });
    await app.nodes.shot_list.children[0].children[0].dispatch("click");
    app.nodes.edit_shot_prompt.value = "cinematic hero reveal at sunrise";
    app.nodes.edit_shot_negative_prompt.value = "blur, artifacts";
    await app.nodes.edit_shot_form.dispatch("submit", { preventDefault() {} });
    await app.nodes.generate_shot_button.dispatch("click");

    const context = JSON.parse(app.sessionValues.get("pas.production.generation-context"));
    assert.equal(context.projectId, project.id);
    assert.equal(context.sceneId, app.scenes.get(project.id)[0].id);
    assert.equal(context.shotName, "Hero reveal");
    assert.equal(context.prompt, "cinematic hero reveal at sunrise");
    assert.equal(context.negativePrompt, "blur, artifacts");
    assert.deepEqual(app.navigation, ["/Text2Image?productionShot=1"]);
});

test("verifies project media and renders per-asset integrity findings without mutating project data", async () => {
    const project = makeProject("project-integrity", "Integrity production");
    project.assets = [{ id: "asset-health", fileName: "hero.png", mediaKind: "Image", origin: "Imported",
        mediaType: "image/png", sha256: "expected", createdUtc: "2027-01-01T00:00:00Z", contentUrl: "/media/hero.png" }];
    const app = createHarness([project]);
    await app.ready();
    await app.nodes.project_list.children[0].dispatch("click");
    const versionBefore = app.projects.get(project.id).version;
    await app.nodes.verify_asset_integrity.dispatch("click");
    assert(app.calls.some(item => item.url === "/api/production/projects/project-integrity/assets/integrity"));
    assert.equal(app.nodes.asset_integrity_hint.textContent.includes("Missing files"), true);
    const card = app.nodes.asset_library_list.children[0];
    assert(card.children[1].children.some(child => child.textContent === "Missing media"));
    assert.equal(app.projects.get(project.id).version, versionBefore);
});
