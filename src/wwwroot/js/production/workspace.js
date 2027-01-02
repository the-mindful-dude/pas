(() => {
    "use strict";

    const apiBase = "/api/production/projects";
    const state = { projects: [], selectedId: null, selected: null, selectedSceneId: null, selectedShotId: null, historyJobs: [], historyTotal: 0, historyOffset: 0, historyLimit: 25, historyRequest: 0, historyLoading: false, integrityByAsset: new Map(), integrityBusy: false, busy: false };
    const byId = (id) => document.getElementById(id);
    const elements = {
        status: byId("workspace_status"),
        list: byId("project_list"),
        count: byId("project_count"),
        filter: byId("project_filter"),
        empty: byId("project_empty_state"),
        detail: byId("project_detail"),
        createForm: byId("create_project_form"),
        createButton: byId("create_project_button"),
        editForm: byId("edit_project_form"),
        saveButton: byId("save_project_button"),
        projectsPanel: byId("production_projects_panel"),
        createPanel: byId("production_create_panel"),
        workspaceGrid: byId("production_workspace_grid")
    };

    function setStatus(message = "", kind = "") {
        elements.status.textContent = message;
        elements.status.className = "production-status" + (kind ? " is-" + kind : "");
    }

    async function request(path = "", options = {}) {
        const response = await fetch(apiBase + path, {
            ...options,
            headers: { "Accept": "application/json", ...(options.body ? { "Content-Type": "application/json" } : {}), ...(options.headers || {}) }
        });
        if (!response.ok) {
            let detail = {};
            try { detail = await response.json(); } catch { /* Non-JSON error body. */ }
            const validation = detail.errors ? Object.values(detail.errors).flat().join(" ") : "";
            const error = new Error(validation || detail.message || detail.code || `Request failed (${response.status}).`);
            error.code = detail.code;
            error.status = response.status;
            throw error;
        }
        if (response.status === 204) return null;
        return response.json();
    }

    function dateLabel(value) {
        if (!value) return "No activity";
        const date = new Date(value);
        return Number.isNaN(date.getTime()) ? "Unknown date" : new Intl.DateTimeFormat(undefined, { dateStyle: "medium" }).format(date);
    }

    function element(tag, className, text) {
        const node = document.createElement(tag);
        if (className) node.className = className;
        if (text !== undefined) node.textContent = text;
        return node;
    }

    function renderList() {
        const query = elements.filter.value.trim().toLocaleLowerCase();
        const filtered = state.projects.filter(project => `${project.name} ${project.description} ${project.status}`.toLocaleLowerCase().includes(query));
        elements.list.replaceChildren();
        elements.count.textContent = `${state.projects.length} project${state.projects.length === 1 ? "" : "s"}`;
        if (!filtered.length) {
            elements.list.append(element("div", "production-no-projects", state.projects.length ? "No projects match this filter." : "No projects yet. Create one to start organizing production."));
            return;
        }
        for (const project of filtered) {
            const button = element("button", "production-project-card");
            button.type = "button";
            button.dataset.projectId = project.id;
            button.setAttribute("aria-current", String(project.id === state.selectedId));
            const main = element("div", "production-project-card-main");
            main.append(element("strong", "", project.name));
            main.append(element("p", "", project.description || "No description"));
            const meta = element("div", "production-project-card-meta");
            const status = element("span", "production-pill" + (project.status.toLowerCase() === "archived" ? " is-archived" : ""), project.status);
            meta.append(status, element("span", "production-pill", `${project.sceneCount} scenes`), element("span", "production-pill", `${project.shotCount} shots`));
            main.append(meta);
            button.append(main, element("time", "", dateLabel(project.updatedUtc)));
            button.addEventListener("click", () => selectProject(project.id).catch(() => {}));
            elements.list.append(button);
        }
    }

    function populateGenerationHistoryFilters(scenes) {
        const sceneSelect = byId("generation_history_scene");
        const shotSelect = byId("generation_history_shot");
        const previousScene = sceneSelect.value;
        const previousShot = shotSelect.value;
        sceneSelect.replaceChildren(element("option", "", "All scenes"));
        sceneSelect.children[0].value = "";
        const sceneRecords = Array.isArray(scenes) ? scenes : [];
        for (const scene of sceneRecords) {
            const option = element("option", "", scene.name);
            option.value = scene.id;
            sceneSelect.append(option);
        }
        sceneSelect.value = sceneRecords.some(scene => scene.id === previousScene) ? previousScene : "";

        const shots = sceneRecords
            .filter(scene => !sceneSelect.value || scene.id === sceneSelect.value)
            .flatMap(scene => scene.shots.map(shot => ({ ...shot, sceneName: scene.name })));
        shotSelect.replaceChildren(element("option", "", "All shots"));
        shotSelect.children[0].value = "";
        for (const shot of shots) {
            const option = element("option", "", sceneSelect.value ? shot.name : shot.sceneName + " / " + shot.name);
            option.value = shot.id;
            shotSelect.append(option);
        }
        shotSelect.value = shots.some(shot => shot.id === previousShot) ? previousShot : "";
        shotSelect.disabled = shots.length === 0;
    }

    function renderGenerationHistory(append = false) {
        const list = byId("generation_history_list");
        if (!append) list.replaceChildren();
        const records = state.historyJobs;
        byId("generation_history_count").textContent = state.historyTotal + (state.historyTotal === 1 ? " job" : " jobs");
        if (!records.length && !state.historyLoading) {
            list.replaceChildren(element("div", "production-history-empty",
                state.historyTotal ? "No generation jobs match these filters." : "No generation jobs have been recorded for this project yet."));
        }
        for (const job of (append ? records.slice(state.historyRendered || 0) : records)) {
            const row = element("article", "production-generation-job");
            const identity = element("div", "production-generation-job-identity");
            identity.append(element("strong", "", job.engineKey || "Generation job"),
                element("span", "", [job.sceneId ? "Scene linked" : "Project-level", job.shotId ? "Shot linked" : null, dateLabel(job.createdUtc)].filter(Boolean).join(" · ")));
            const status = element("span", "production-job-state is-" + String(job.status || "queued").toLowerCase(), job.status || "Queued");
            const progress = element("div", "production-job-progress");
            const track = element("span", "production-job-progress-track");
            const fill = element("span", "production-job-progress-fill");
            fill.style.width = Math.max(0, Math.min(100, Number(job.progress) || 0)) + "%";
            track.append(fill);
            progress.append(track, element("small", "", job.status === "Succeeded" ? "100%" : String(Math.max(0, Number(job.progress) || 0)) + "%"));
            const detail = element("p", "production-generation-job-detail", job.errorMessage || (job.outputAssetIds?.length ? String(job.outputAssetIds.length) + " output asset(s)" : job.dispatchReference || "Awaiting backend dispatch"));
            row.append(identity, status, progress, detail);
            if (job.sceneId && job.shotId) {
                const open = element("button", "production-history-open-shot", "Open shot");
                open.type = "button";
                open.addEventListener("click", () => {
                    state.selectedSceneId = job.sceneId;
                    state.selectedShotId = job.shotId;
                    renderProductionOutline(state.selected);
                    byId("shot_editor_title").scrollIntoView?.({ behavior: "smooth", block: "center" });
                });
                row.append(open);
            }
            list.append(row);
        }
        state.historyRendered = records.length;
        const more = byId("generation_history_load_more");
        more.hidden = state.historyOffset >= state.historyTotal;
        more.disabled = state.historyLoading;
        more.textContent = state.historyLoading ? "Loading…" : "Load more";
    }

    async function loadGenerationHistory(reset = true) {
        if (!state.selectedId) return;
        const requestId = ++state.historyRequest;
        if (reset) {
            state.historyOffset = 0;
            state.historyTotal = 0;
            state.historyJobs = [];
            state.historyRendered = 0;
            renderGenerationHistory(false);
        }
        state.historyLoading = true;
        renderGenerationHistory(!reset);
        const params = new URLSearchParams({
            offset: String(state.historyOffset),
            limit: String(state.historyLimit)
        });
        const search = byId("generation_history_search").value.trim();
        const status = byId("generation_history_status").value;
        const sceneId = byId("generation_history_scene").value;
        const shotId = byId("generation_history_shot").value;
        if (search) params.set("search", search);
        if (status) params.set("status", status);
        if (sceneId) params.set("sceneId", sceneId);
        if (shotId) params.set("shotId", shotId);
        const projectId = state.selectedId;
        try {
            const page = await request("/" + encodeURIComponent(projectId) + "/generation-jobs?" + params.toString());
            if (requestId !== state.historyRequest || projectId !== state.selectedId) return;
            state.historyTotal = page.total;
            state.historyJobs = reset ? page.jobs : state.historyJobs.concat(page.jobs);
            state.historyOffset = state.historyJobs.length;
            state.historyLoading = false;
            renderGenerationHistory(false);
        } catch (error) {
            if (requestId !== state.historyRequest) return;
            state.historyLoading = false;
            renderGenerationHistory(false);
            setStatus("Unable to load generation history: " + error.message, "error");
        }
    }

    function renderAssetLibrary(assets, archived) {
        const list = byId("asset_library_list");
        const filter = byId("asset_filter");
        const query = filter.value.trim().toLocaleLowerCase();
        const records = Array.isArray(assets) ? assets : [];
        const duplicateCounts = new Map();
        for (const asset of records) {
            if (!asset.sha256) continue;
            const key = asset.mediaKind + ":" + asset.sha256.toLowerCase();
            duplicateCounts.set(key, (duplicateCounts.get(key) || 0) + 1);
        }
        const filtered = records.filter(asset =>
            [asset.fileName, asset.mediaKind, asset.origin, asset.mediaType].join(" ").toLocaleLowerCase().includes(query));
        byId("asset_library_count").textContent = records.length + (records.length === 1 ? " asset" : " assets");
        byId("asset_upload_input").disabled = archived;
        list.replaceChildren();
        if (!filtered.length) {
            list.append(element("div", "production-history-empty",
                records.length ? "No assets match this filter." : "No project media yet. Add a reference file or generate an output."));
            return;
        }
        for (const asset of filtered) {
            const card = element("article", "production-asset-card");
            const preview = element("div", "production-asset-preview");
            const source = asset.contentUrl;
            if (asset.mediaKind === "Image") {
                const image = element("img", "", "");
                image.src = source;
                image.alt = asset.fileName || "Project image";
                image.loading = "lazy";
                preview.append(image);
            } else if (asset.mediaKind === "Video") {
                const video = element("video", "", "");
                video.src = source;
                video.controls = true;
                video.preload = "metadata";
                preview.append(video);
            } else if (asset.mediaKind === "Audio") {
                const audio = element("audio", "", "");
                audio.src = source;
                audio.controls = true;
                audio.preload = "metadata";
                preview.append(audio);
            } else {
                preview.append(element("span", "production-asset-file-mark", "FILE"));
            }
            const body = element("div", "production-asset-copy");
            body.append(element("strong", "", asset.fileName || "Untitled media"));
            body.append(element("span", "", [asset.mediaKind, asset.origin, dateLabel(asset.createdUtc)].join(" · ")));
            const duplicateKey = asset.mediaKind + ":" + String(asset.sha256 || "").toLowerCase();
            if (asset.sha256 && duplicateCounts.get(duplicateKey) > 1)
                body.append(element("span", "production-pill is-warning", "Duplicate content"));
            if (asset.sourceGenerationJobId)
                body.append(element("span", "production-pill", "Retained generation output"));
            const integrity = state.integrityByAsset.get(asset.id);
            if (integrity) {
                const statusLabel = {
                    Healthy: "Verified",
                    Missing: "Missing media",
                    Unreadable: "Unreadable media",
                    InvalidFormat: "Invalid media format",
                    HashMismatch: "Integrity mismatch",
                    MetadataMismatch: "Metadata mismatch"
                }[integrity.status] || "Needs attention";
                body.append(element("span", "production-pill " + (integrity.status === "Healthy" ? "is-success" : "is-warning"), statusLabel));
                if (integrity.status !== "Healthy") {
                    body.append(element("small", "production-asset-integrity-detail",
                        integrity.detail || "Restore from a known-good production archive or re-import the original media."));
                    const observed = [integrity.actualMediaType ? "Detected " + integrity.actualMediaType : null,
                        integrity.actualLength !== null && integrity.actualLength !== undefined ? Number(integrity.actualLength).toLocaleString() + " bytes" : null,
                        integrity.actualSha256 ? "SHA-256 " + integrity.actualSha256.slice(0, 12) + "…" : null].filter(Boolean).join(" · ");
                    if (observed) body.append(element("small", "production-asset-integrity-observed", observed));
                }
            }
            const references = (state.selected?.scenes || []).flatMap(scene =>
                scene.shots.flatMap(shot => (shot.assets || [])
                    .filter(link => link.assetId === asset.id)
                    .map(link => ({ sceneId: scene.id, shotId: shot.id, sceneName: scene.name, shotName: shot.name, usage: link.usage }))));
            for (const reference of references) {
                const referenceRow = element("div", "production-asset-reference");
                referenceRow.append(element("span", "", "Used by " + reference.sceneName + " / " + reference.shotName + " · " + reference.usage));
                const detach = element("button", "production-button production-button-secondary", "Detach");
                detach.type = "button";
                detach.disabled = archived;
                detach.addEventListener("click", () => detachShotAsset(asset, reference).catch(() => {}));
                referenceRow.append(detach);
                body.append(referenceRow);
            }
            const actions = element("div", "production-asset-actions");
            const open = element("a", "production-button production-button-secondary", "Open");
            open.href = source;
            open.target = "_blank";
            open.rel = "noopener";
            const download = element("a", "production-asset-download", "Download");
            download.href = source;
            download.download = asset.fileName || "production-media";
            const remove = element("button", "production-button production-button-danger", "Remove");
            remove.type = "button";
            remove.disabled = archived || Boolean(asset.sourceGenerationJobId) || references.length > 0;
            remove.title = asset.sourceGenerationJobId
                ? "Generation outputs are retained with their history."
                : references.length ? "Detach this asset from every shot before removing it."
                    : archived ? "Restore the project before removing assets." : "Remove this asset from the project.";
            remove.addEventListener("click", () => removeProjectAsset(asset).catch(() => {}));
            actions.append(open, download, remove);
            body.append(actions);
            card.append(preview, body);
            list.append(card);
        }
    }

    async function verifyAssetIntegrity() {
        if (!state.selected || state.integrityBusy) return;
        const projectId = state.selected.project.id;
        state.integrityBusy = true;
        const button = byId("verify_asset_integrity");
        button.disabled = true;
        byId("asset_integrity_hint").textContent = "Reading and hashing registered media. Large libraries may take some time…";
        try {
            const report = await request("/" + encodeURIComponent(projectId) + "/assets/integrity");
            if (state.selected?.project.id !== projectId) return;
            state.integrityByAsset = new Map(report.assets.map(item => [item.assetId, item]));
            const issues = report.total - report.healthy;
            byId("asset_integrity_hint").textContent = issues === 0
                ? "Verified " + report.healthy + " of " + report.total + " assets. No integrity issues found."
                : "Verified " + report.total + " assets: " + report.healthy + " healthy; " +
                    report.missing + " missing, " + report.unreadable + " unreadable, " + report.invalidFormat +
                    " invalid format, " + report.hashMismatch + " hash mismatch, " + report.metadataMismatch +
                    " metadata mismatch. Restore missing media from a backup or re-import; replace mismatched bytes only from a trusted source.";
            renderAssetLibrary(state.selected.assets, state.selected.project.status.toLowerCase() === "archived");
            setStatus(issues === 0 ? "Media integrity verification completed." : "Media integrity issues detected. No files were changed.", issues === 0 ? "success" : "info");
        } catch (error) {
            byId("asset_integrity_hint").textContent = "Media verification failed: " + error.message;
            setStatus(error.message, "error");
        } finally {
            state.integrityBusy = false;
            button.disabled = false;
        }
    }

    async function detachShotAsset(asset, reference) {
        if (!state.selected || state.busy || !asset || !reference) return;
        const project = state.selected.project;
        if (project.status.toLowerCase() === "archived") return;
        if (!window.confirm("Detach “" + (asset.fileName || "this asset") + "” from “" + reference.shotName + "”? The project asset will remain in the library.")) return;
        setBusy(true);
        try {
            await request("/" + encodeURIComponent(project.id) + "/scenes/" + encodeURIComponent(reference.sceneId)
                + "/shots/" + encodeURIComponent(reference.shotId) + "/assets/" + encodeURIComponent(asset.id)
                + "?usage=" + encodeURIComponent(reference.usage), {
                    method: "DELETE",
                    headers: { "If-Match": String(project.version) }
                });
            await loadProjects(project.id);
            setStatus("Shot reference detached. The asset remains in the project library.", "success");
        } catch (error) {
            setStatus(error.message, "error");
            if (error.code === "project.concurrency_conflict") {
                try { await loadProjects(project.id); } catch { /* Preserve the original conflict. */ }
            }
        } finally { setBusy(false); }
    }

    async function removeProjectAsset(asset) {
        if (!state.selected || state.busy || !asset) return;
        const project = state.selected.project;
        if (project.status.toLowerCase() === "archived" || asset.sourceGenerationJobId) return;
        if (!window.confirm("Remove “" + (asset.fileName || "this asset") + "”? The media file will be deleted if no production records reference it.")) return;
        setBusy(true);
        try {
            const result = await request("/" + encodeURIComponent(project.id) + "/assets/" + encodeURIComponent(asset.id), {
                method: "DELETE",
                headers: { "If-Match": String(project.version) }
            });
            await loadProjects(project.id);
            setStatus(result.cleanupDeferred
                ? "Asset removed from the project. Physical file cleanup was deferred."
                : "Asset removed from the project.", result.cleanupDeferred ? "info" : "success");
        } catch (error) {
            setStatus(error.message, "error");
            if (error.code === "project.concurrency_conflict" || error.code === "project.asset.in_use") {
                try { await loadProjects(project.id); } catch { /* Preserve the original action error. */ }
            }
        } finally { setBusy(false); }
    }

    async function uploadProjectAsset(file) {
        if (!state.selected || !file) return;
        const project = state.selected.project;
        const input = byId("asset_upload_input");
        input.disabled = true;
        byId("asset_upload_hint").textContent = "Uploading and validating media…";
        const form = new FormData();
        form.append("file", file, file.name);
        if (state.selectedSceneId && state.selectedShotId) {
            form.append("sceneId", state.selectedSceneId);
            form.append("shotId", state.selectedShotId);
            form.append("usage", "Reference");
        }
        try {
            const response = await fetch(apiBase + "/" + encodeURIComponent(project.id) + "/media", {
                method: "POST",
                headers: { "Accept": "application/json", "If-Match": String(project.version) },
                body: form
            });
            if (!response.ok) {
                let detail = {};
                try { detail = await response.json(); } catch { /* Keep a useful HTTP fallback. */ }
                throw new Error(detail.message || detail.code || "Media upload failed (" + response.status + ").");
            }
            await loadProjects(project.id);
            setStatus("Media added to the project asset library.", "success");
        } catch (error) {
            setStatus(error.message, "error");
            if (error.message.includes("concurrency") || error.message.includes("version")) {
                try { await loadProjects(project.id); } catch { /* Preserve the upload failure. */ }
            }
        } finally {
            input.value = "";
            input.disabled = state.selected?.project.status.toLowerCase() === "archived";
            byId("asset_upload_hint").textContent = "PNG, JPEG, GIF, WebP, MP4, WebM, WAV or MP3 · up to 256 MB";
        }
    }

    function renderDetails(details) {
        const project = details.project;
        state.selected = details;
        state.selectedId = project.id;
        elements.projectsPanel.hidden = true;
        elements.createPanel.hidden = true;
        elements.workspaceGrid.classList.add("has-selected-project");
        byId("workspace_title").textContent = project.name;
        byId("workspace_description").textContent = "Production overview · organize scenes, design shots and prepare generation."; 
        byId("back_to_projects").hidden = false;
        elements.empty.hidden = true;
        elements.detail.hidden = false;
        byId("detail_status").textContent = project.status.toUpperCase();
        byId("detail_name").textContent = project.name;
        byId("detail_description").textContent = project.description || "No description has been added.";
        byId("metric_scenes").textContent = project.sceneCount;
        byId("metric_shots").textContent = project.shotCount;
        byId("metric_assets").textContent = project.assetCount;
        byId("metric_generations").textContent = project.generationCount;
        byId("detail_created").textContent = "Created " + dateLabel(project.createdUtc);
        byId("detail_updated").textContent = "Updated " + dateLabel(project.updatedUtc);
        byId("detail_version").textContent = "Version " + project.version;
        const archived = project.status.toLowerCase() === "archived";
        byId("archive_project_button").hidden = archived;
        byId("restore_project_button").hidden = !archived || !project.canRestore;
        byId("edit_project_button").hidden = archived;
        renderProductionOutline(details);
        populateGenerationHistoryFilters(details.scenes);
        state.historyRequest++;
        state.historyJobs = [];
        state.historyOffset = 0;
        state.historyTotal = 0;
        state.historyRendered = 0;
        loadGenerationHistory(true);
        state.integrityByAsset = new Map();
        byId("asset_integrity_hint").textContent = "Media verification reads every registered file and does not modify or repair data.";
        renderAssetLibrary(details.assets, archived);
        elements.editForm.hidden = true;
        renderList();
    }

    async function loadProjects(preferredId = state.selectedId) {
        const projects = await request();
        state.projects = Array.isArray(projects) ? projects : [];
        renderList();
        const selected = state.projects.find(project => project.id === preferredId);
        if (selected) {
            await selectProject(selected.id, false);
        } else {
            state.selectedId = null;
            state.selected = null;
            elements.detail.hidden = true;
            elements.empty.hidden = false;
            elements.projectsPanel.hidden = false;
            elements.createPanel.hidden = false;
            elements.workspaceGrid.classList.remove("has-selected-project");
            byId("workspace_title").textContent = "Project workspace";
            byId("workspace_description").textContent = "Organize projects, review production progress and manage project lifecycle.";
            byId("back_to_projects").hidden = true;
        }
    }

    async function selectProject(id, showError = true) {
        try {
            const details = await request("/" + encodeURIComponent(id));
            renderDetails(details);
            if (showError) setStatus("");
        } catch (error) {
            if (showError) setStatus(error.message, "error");
            throw error;
        }
    }

    function setBusy(busy) {
        state.busy = busy;
        elements.createButton.disabled = busy;
        elements.saveButton.disabled = busy;
    }

    elements.createForm.addEventListener("submit", async event => {
        event.preventDefault();
        if (state.busy) return;
        const name = byId("new_project_name").value.trim();
        const description = byId("new_project_description").value.trim();
        if (!name) { setStatus("A project name is required.", "error"); return; }
        setBusy(true);
        try {
            const created = await request("", { method: "POST", body: JSON.stringify({ name, description }) });
            elements.createForm.reset();
            await loadProjects(created.id);
            setStatus("Project created.", "success");
        } catch (error) {
            setStatus(error.message, "error");
        } finally { setBusy(false); }
    });

    byId("verify_asset_integrity").addEventListener("click", () => verifyAssetIntegrity().catch(() => {}));

    byId("edit_project_button").addEventListener("click", () => {
        if (!state.selected) return;
        byId("edit_project_name").value = state.selected.project.name;
        byId("edit_project_description").value = state.selected.project.description || "";
        elements.editForm.hidden = false;
        byId("edit_project_name").focus();
    });

    byId("cancel_edit_project").addEventListener("click", () => { elements.editForm.hidden = true; });

    elements.editForm.addEventListener("submit", async event => {
        event.preventDefault();
        if (!state.selected || state.busy) return;
        const project = state.selected.project;
        const name = byId("edit_project_name").value.trim();
        const description = byId("edit_project_description").value.trim();
        if (!name) { setStatus("A project name is required.", "error"); return; }
        setBusy(true);
        try {
            await request("/" + encodeURIComponent(project.id), {
                method: "PUT",
                headers: { "If-Match": String(project.version) },
                body: JSON.stringify({ name, description })
            });
            await loadProjects(project.id);
            setStatus("Project details saved.", "success");
        } catch (error) {
            setStatus(error.message, "error");
            if (error.code === "project.concurrency_conflict" || error.message.includes("changed after")) {
                try { await loadProjects(project.id); } catch { /* Keep the original conflict visible. */ }
            }
        } finally { setBusy(false); }
    });

    async function archiveProject() {
        if (!state.selected || state.busy) return;
        const project = state.selected.project;
        if (!window.confirm("Archive this project? Its scenes, assets and generation history will be retained.")) return;
        setBusy(true);
        try {
            await request("/" + encodeURIComponent(project.id) + "/archive", {
                method: "POST",
                headers: { "If-Match": String(project.version) }
            });
            await loadProjects(project.id);
            setStatus("Project archived.", "success");
        } catch (error) {
            setStatus(error.message, "error");
            try { await loadProjects(project.id); } catch { /* Preserve the action error. */ }
        } finally { setBusy(false); }
    }

    function exportSelectedProduction() {
        const project = state.selected?.project;
        if (!project) return;
        const link = element("a", "", "");
        link.href = apiBase + "/" + encodeURIComponent(project.id) + "/export";
        link.download = (project.name || "production").trim().replace(/[^a-z0-9._-]+/gi, "-") + ".pasprod";
        link.click();
        setStatus("Production archive download requested.", "success");
    }

    async function importProductionArchive(file) {
        if (!file) return;
        const input = byId("production_import_input");
        input.disabled = true;
        setStatus("Validating archive and restoring production data…", "info");
        try {
            const response = await fetch(apiBase + "/import", {
                method: "POST",
                headers: {
                    "Accept": "application/json",
                    "Content-Type": "application/vnd.pas.production+zip"
                },
                body: file
            });
            if (!response.ok) {
                let detail = {};
                try { detail = await response.json(); } catch { /* Keep the HTTP status fallback. */ }
                throw new Error(detail.message || detail.detail || detail.code || "Production import failed (" + response.status + ").");
            }
            const imported = await response.json();
            await loadProjects(imported.id);
            setStatus("Production imported with its scenes, shots, media and generation history.", "success");
        } catch (error) {
            setStatus(error.message, "error");
        } finally {
            input.value = "";
            input.disabled = false;
        }
    }

    byId("archive_project_button").addEventListener("click", () =>
        archiveProject());

    byId("export_project_button").addEventListener("click", exportSelectedProduction);
    byId("production_import_input").addEventListener("change", event => {
        const file = event.target.files?.[0];
        if (file) return importProductionArchive(file);
    });

    byId("asset_filter").addEventListener("input", () => {
        if (state.selected) renderAssetLibrary(state.selected.assets, state.selected.project.status.toLowerCase() === "archived");
    });
    byId("asset_upload_input").addEventListener("change", event => {
        const file = event.target.files?.[0];
        if (file) uploadProjectAsset(file);
    });

    async function restoreProject() {
        if (!state.selected || state.busy) return;
        const project = state.selected.project;
        if (!project.canRestore) { setStatus("This legacy archived project has no recoverable lifecycle snapshot.", "error"); return; }
        if (!window.confirm("Restore this project and return its scenes and shots to their previous lifecycle states?")) return;
        setBusy(true);
        try {
            await request("/" + encodeURIComponent(project.id) + "/restore", {
                method: "POST",
                headers: { "If-Match": String(project.version) }
            });
            await loadProjects(project.id);
            setStatus("Project restored with its previous lifecycle states.", "success");
        } catch (error) {
            setStatus(error.message, "error");
            try { await loadProjects(project.id); } catch { /* Preserve the action error. */ }
        } finally { setBusy(false); }
    }

    byId("restore_project_button").addEventListener("click", () => restoreProject());



    function selectedScene() {
        return state.selected?.scenes.find(scene => scene.id === state.selectedSceneId) || null;
    }

    function selectedShot() {
        const scene = selectedScene();
        return scene?.shots.find(shot => shot.id === state.selectedShotId) || null;
    }

    function renderProductionOutline(details) {
        const scenes = byId("scene_list");
        scenes.replaceChildren();
        byId("scene_count").textContent = String(details.scenes.length).padStart(2, "0");
        const projectArchived = details.project.status.toLowerCase() === "archived";
        byId("create_scene_form").hidden = projectArchived;
        if (projectArchived) byId("edit_scene_form").hidden = true;
        byId("scene_placeholder").hidden = false;
        byId("scene_workspace").hidden = true;
        if (!details.scenes.length) {
            scenes.append(element("div", "production-scenes-empty", "No scenes yet. Add the first scene to establish the production sequence."));
            state.selectedSceneId = null;
            state.selectedShotId = null;
            return;
        }
        if (!details.scenes.some(scene => scene.id === state.selectedSceneId))
            state.selectedSceneId = details.scenes[0].id;
        for (const scene of details.scenes) {
            const row = element("article", "production-scene-row");
            const button = element("button", "production-scene-card");
            button.type = "button";
            button.dataset.sceneId = scene.id;
            button.setAttribute("aria-current", String(scene.id === state.selectedSceneId));
            const index = element("span", "production-scene-index", String(scene.order + 1).padStart(2, "0"));
            const body = element("span", "production-scene-card-body");
            body.append(element("strong", "", scene.name), element("small", "", `${scene.shots.length} shots · ${scene.status}`));
            button.append(index, body, element("span", "production-scene-chevron", "›"));
            button.addEventListener("click", () => {
                state.selectedSceneId = scene.id;
                state.selectedShotId = null;
                byId("edit_scene_form").hidden = true;
                renderProductionOutline(state.selected);
            });
            const actions = element("div", "production-scene-actions");
            const up = element("button", "production-icon-button", "↑");
            up.type = "button"; up.title = "Move scene up"; up.setAttribute("aria-label", "Move scene up");
            up.disabled = projectArchived || scene.status === "Archived" || scene.order === 0;
            up.addEventListener("click", () => moveScene(scene, scene.order - 1));
            const down = element("button", "production-icon-button", "↓");
            down.type = "button"; down.title = "Move scene down"; down.setAttribute("aria-label", "Move scene down");
            down.disabled = projectArchived || scene.status === "Archived" || scene.order === details.scenes.length - 1;
            down.addEventListener("click", () => moveScene(scene, scene.order + 1));
            actions.append(up, down);
            row.append(button, actions);
            scenes.append(row);
        }
        const scene = selectedScene();
        if (!scene) return;
        byId("scene_placeholder").hidden = true;
        byId("scene_workspace").hidden = false;
        byId("scene_position").textContent = `SCENE ${String(scene.order + 1).padStart(2, "0")} · ${scene.status.toUpperCase()}`;
        byId("selected_scene_name").textContent = scene.name;
        byId("selected_scene_description").textContent = scene.description || "No scene notes yet. Add a description to capture the setting and narrative intent.";
        const sceneArchived = scene.status.toLowerCase() === "archived";
        byId("archive_scene_button").hidden = projectArchived || sceneArchived;
        byId("edit_scene_button").hidden = projectArchived || sceneArchived;
        byId("create_shot_form").hidden = projectArchived || sceneArchived;
        if (!scene.shots.some(shot => shot.id === state.selectedShotId)) state.selectedShotId = null;
        renderShotList(scene, projectArchived);
        renderShotEditor(scene, projectArchived);
    }

    function renderShotList(scene, projectArchived) {
        const list = byId("shot_list");
        list.replaceChildren();
        if (!scene.shots.length) {
            list.append(element("div", "production-shots-empty", "This scene has no shots yet. Add a shot to define its visual sequence."));
            return;
        }
        for (const shot of scene.shots) {
            const row = element("article", "production-shot-card" + (shot.id === state.selectedShotId ? " is-selected" : ""));
            const select = element("button", "production-shot-select");
            select.type = "button";
            select.dataset.shotId = shot.id;
            const index = element("span", "production-shot-index", String(shot.order + 1).padStart(2, "0"));
            const copy = element("span", "production-shot-copy");
            copy.append(element("strong", "", shot.name), element("small", "", shot.creativeBrief || shot.prompt || "No creative brief yet"));
            const status = element("span", "production-shot-status is-" + shot.status.toLowerCase(), shot.status);
            select.setAttribute("aria-pressed", String(shot.id === state.selectedShotId));
            select.append(index, copy, status);
            select.addEventListener("click", () => {
                state.selectedShotId = shot.id;
                renderShotList(scene, projectArchived);
                renderShotEditor(scene, projectArchived);
            });
            row.append(select);
            const actions = element("div", "production-shot-actions");
            const up = element("button", "production-icon-button", "↑");
            up.type = "button"; up.title = "Move shot up"; up.setAttribute("aria-label", "Move shot up");
            up.disabled = projectArchived || scene.status === "Archived" || shot.status === "Archived" || shot.order === 0;
            up.addEventListener("click", () => moveShot(shot, shot.order - 1));
            const down = element("button", "production-icon-button", "↓");
            down.type = "button"; down.title = "Move shot down"; down.setAttribute("aria-label", "Move shot down");
            down.disabled = projectArchived || scene.status === "Archived" || shot.status === "Archived" || shot.order === scene.shots.length - 1;
            down.addEventListener("click", () => moveShot(shot, shot.order + 1));
            const archive = element("button", "production-icon-button production-icon-danger", "···");
            archive.type = "button"; archive.title = "Archive shot"; archive.setAttribute("aria-label", "Archive shot");
            archive.hidden = projectArchived || scene.status === "Archived" || shot.status === "Archived";
            archive.addEventListener("click", () => archiveShot(shot));
            actions.append(up, down, archive);
            row.append(actions);
            list.append(row);
        }
    }

    function renderShotEditor(scene, projectArchived) {
        const form = byId("edit_shot_form");
        const shot = selectedShot();
        form.hidden = !shot;
        if (!shot) return;
        byId("shot_editor_title").textContent = shot.name;
        byId("shot_editor_status").textContent = shot.status.toUpperCase();
        byId("edit_shot_name").value = shot.name;
        byId("edit_shot_brief").value = shot.creativeBrief || "";
        byId("edit_shot_prompt").value = shot.prompt || "";
        byId("edit_shot_negative_prompt").value = shot.negativePrompt || "";
        byId("edit_shot_duration").value = shot.durationMilliseconds ?? "";
        const disabled = projectArchived || scene.status === "Archived" || shot.status === "Archived";
        for (const input of form.querySelectorAll("input, textarea, button[type=submit]")) input.disabled = disabled;
        if (disabled) {
            byId("save_shot_button").textContent = "Archived shot";
        } else {
            byId("save_shot_button").textContent = "Save shot";
        }
    }

    async function mutateWorkspace(path, method, body, successMessage) {
        if (!state.selected || state.busy) return;
        const project = state.selected.project;
        setBusy(true);
        try {
            await request("/" + encodeURIComponent(project.id) + path, {
                method,
                headers: { "If-Match": String(project.version) },
                ...(body ? { body: JSON.stringify({ ...body, version: project.version }) } : {})
            });
            await loadProjects(project.id);
            setStatus(successMessage, "success");
        } catch (error) {
            setStatus(error.message, "error");
            if (error.code === "project.concurrency_conflict") {
                try { await loadProjects(project.id); } catch { /* Keep conflict visible. */ }
            }
        } finally { setBusy(false); }
    }

    async function moveScene(scene, order) {
        await mutateWorkspace(`/scenes/${encodeURIComponent(scene.id)}/move`, "POST", { order }, "Scene order updated.");
    }

    async function moveShot(shot, order) {
        const scene = selectedScene();
        if (!scene) return;
        await mutateWorkspace(`/scenes/${encodeURIComponent(scene.id)}/shots/${encodeURIComponent(shot.id)}/move`, "POST", { order }, "Shot order updated.");
    }

    async function archiveShot(shot) {
        const scene = selectedScene();
        if (!scene || !window.confirm(`Archive "${shot.name}"? Its generation history and asset references will be retained.`)) return;
        await mutateWorkspace(`/scenes/${encodeURIComponent(scene.id)}/shots/${encodeURIComponent(shot.id)}/archive`, "POST", null, "Shot archived.");
    }

    byId("create_scene_form").addEventListener("submit", async event => {
        event.preventDefault();
        const name = byId("new_scene_name").value.trim();
        if (!name || !state.selected || state.busy) return;
        const project = state.selected.project;
        const previousSceneIds = new Set(state.selected.scenes.map(scene => scene.id));
        setBusy(true);
        try {
            await request(`/${encodeURIComponent(project.id)}/scenes`, { method: "POST", headers: { "If-Match": String(project.version) }, body: JSON.stringify({ name, version: project.version }) });
            byId("new_scene_name").value = "";
            await loadProjects(project.id);
            const added = state.selected.scenes.find(scene => !previousSceneIds.has(scene.id));
            if (added) state.selectedSceneId = added.id;
            renderProductionOutline(state.selected);
            setStatus("Scene added to the production outline.", "success");
        } catch (error) { setStatus(error.message, "error"); }
        finally { setBusy(false); }
    });

    byId("edit_scene_button").addEventListener("click", () => {
        const scene = selectedScene();
        if (!scene) return;
        byId("edit_scene_name").value = scene.name;
        byId("edit_scene_description").value = scene.description || "";
        byId("edit_scene_form").hidden = false;
        byId("edit_scene_name").focus();
    });
    byId("cancel_edit_scene").addEventListener("click", () => { byId("edit_scene_form").hidden = true; });
    byId("edit_scene_form").addEventListener("submit", async event => {
        event.preventDefault();
        const scene = selectedScene();
        if (!scene) return;
        await mutateWorkspace(`/scenes/${encodeURIComponent(scene.id)}`, "PUT", {
            name: byId("edit_scene_name").value.trim(),
            description: byId("edit_scene_description").value.trim()
        }, "Scene details saved.");
        byId("edit_scene_form").hidden = true;
    });
    byId("archive_scene_button").addEventListener("click", async () => {
        const scene = selectedScene();
        if (!scene || !window.confirm(`Archive "${scene.name}" and its shots? Existing history and assets will be retained.`)) return;
        await mutateWorkspace(`/scenes/${encodeURIComponent(scene.id)}/archive`, "POST", null, "Scene archived.");
    });
    byId("create_shot_form").addEventListener("submit", async event => {
        event.preventDefault();
        const scene = selectedScene();
        const name = byId("new_shot_name").value.trim();
        if (!scene || !name) return;
        await mutateWorkspace(`/scenes/${encodeURIComponent(scene.id)}/shots`, "POST", { name }, "Shot added to scene.");
        byId("new_shot_name").value = "";
    });
    byId("generate_shot_button").addEventListener("click", () => {
        const scene = selectedScene();
        const shot = selectedShot();
        const project = state.selected?.project;
        if (!project || !scene || !shot) return;
        if (project.status.toLowerCase() === "archived" || scene.status.toLowerCase() === "archived" || shot.status.toLowerCase() === "archived") {
            setStatus("Archived production records cannot be sent to generation.", "error");
            return;
        }
        const context = {
            projectId: project.id,
            projectName: project.name,
            sceneId: scene.id,
            sceneName: scene.name,
            shotId: shot.id,
            shotName: shot.name,
            creativeBrief: shot.creativeBrief || "",
            prompt: shot.prompt || "",
            negativePrompt: shot.negativePrompt || "",
            durationMilliseconds: shot.durationMilliseconds ?? null
        };
        try {
            sessionStorage.setItem("pas.production.generation-context", JSON.stringify(context));
            window.location.assign("/Text2Image?productionShot=1");
        } catch (error) {
            setStatus("The browser could not retain this shot context. Check session storage permissions and try again.", "error");
        }
    });

    byId("edit_shot_form").addEventListener("submit", async event => {
        event.preventDefault();
        const scene = selectedScene();
        const shot = selectedShot();
        if (!scene || !shot) return;
        const durationValue = byId("edit_shot_duration").value.trim();
        const duration = durationValue === "" ? null : Number(durationValue);
        if (durationValue !== "" && (!Number.isInteger(duration) || duration < 1 || duration > 3600000)) {
            setStatus("Shot duration must be between 1 ms and 1 hour.", "error");
            return;
        }
        await mutateWorkspace(`/scenes/${encodeURIComponent(scene.id)}/shots/${encodeURIComponent(shot.id)}`, "PUT", {
            name: byId("edit_shot_name").value.trim(),
            creativeBrief: byId("edit_shot_brief").value,
            prompt: byId("edit_shot_prompt").value,
            negativePrompt: byId("edit_shot_negative_prompt").value,
            durationMilliseconds: duration,
            clearDuration: durationValue === ""
        }, "Shot design saved.");
    });

    byId("back_to_projects").addEventListener("click", () => {
        state.selectedId = null;
        state.selected = null;
        state.selectedSceneId = null;
        state.selectedShotId = null;
        elements.detail.hidden = true;
        elements.empty.hidden = false;
        elements.projectsPanel.hidden = false;
        elements.createPanel.hidden = false;
        elements.workspaceGrid.classList.remove("has-selected-project");
        byId("workspace_title").textContent = "Project workspace";
        byId("workspace_description").textContent = "Organize projects, review production progress and manage project lifecycle.";
        byId("back_to_projects").hidden = true;
        renderList();
    });

    byId("refresh_projects").addEventListener("click", async () => {
        try { await loadProjects(); setStatus("Project list refreshed.", "success"); }
        catch (error) { setStatus(error.message, "error"); }
    });
    elements.filter.addEventListener("input", renderList);
    let historySearchDelay;
    byId("generation_history_search").addEventListener("input", () => {
        clearTimeout(historySearchDelay);
        historySearchDelay = setTimeout(() => loadGenerationHistory(true), 250);
    });
    byId("generation_history_status").addEventListener("change", () => loadGenerationHistory(true));
    byId("generation_history_scene").addEventListener("change", () => {
        if (state.selected) populateGenerationHistoryFilters(state.selected.scenes);
        loadGenerationHistory(true);
    });
    byId("generation_history_shot").addEventListener("change", () => loadGenerationHistory(true));
    byId("generation_history_load_more").addEventListener("click", () => {
        if (!state.historyLoading && state.historyOffset < state.historyTotal) loadGenerationHistory(false);
    });

    const returnContext = new URLSearchParams(window.location.search);
    state.selectedSceneId = returnContext.get("sceneId");
    state.selectedShotId = returnContext.get("shotId");
    const requestedProjectId = returnContext.get("projectId");
    loadProjects(requestedProjectId || null).catch(error => {
        elements.list.replaceChildren(element("div", "production-no-projects", "Unable to load project workspaces."));
        setStatus(error.message, "error");
    });
})();
