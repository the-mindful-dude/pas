(() => {
    "use strict";

    const apiBase = "/api/production/projects";
    const state = { projects: [], selectedId: null, selected: null, busy: false };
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
        saveButton: byId("save_project_button")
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

    function renderDetails(details) {
        const project = details.project;
        state.selected = details;
        state.selectedId = project.id;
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
        const scenes = byId("scene_list");
        scenes.replaceChildren();
        if (!details.scenes.length) {
            scenes.append(element("div", "production-scenes-empty", "No scenes have been created in this project."));
        } else {
            for (const scene of details.scenes) {
                const row = element("div", "production-scene-row");
                const title = element("strong", "", `${String(scene.order + 1).padStart(2, "0")} · ${scene.name}`);
                const meta = element("span", "", `${scene.shotCount} shots · ${scene.status}`);
                row.append(title, meta);
                scenes.append(row);
            }
        }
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

    byId("archive_project_button").addEventListener("click", () =>
        archiveProject());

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


    byId("refresh_projects").addEventListener("click", async () => {
        try { await loadProjects(); setStatus("Project list refreshed.", "success"); }
        catch (error) { setStatus(error.message, "error"); }
    });
    elements.filter.addEventListener("input", renderList);

    loadProjects().catch(error => {
        elements.list.replaceChildren(element("div", "production-no-projects", "Unable to load project workspaces."));
        setStatus(error.message, "error");
    });
})();
