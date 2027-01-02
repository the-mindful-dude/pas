from pathlib import Path
import unittest


ROOT = Path(__file__).resolve().parents[2]


class ProductionWorkspaceUiTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.page = (ROOT / "src/Pages/Production/Index.cshtml").read_text(encoding="utf-8-sig")
        cls.script = (ROOT / "src/wwwroot/js/production/workspace.js").read_text(encoding="utf-8")
        cls.styles = (ROOT / "src/wwwroot/css/production-workspace.css").read_text(encoding="utf-8")
        cls.navigation = (ROOT / "src/Pages/Text2Image.cshtml").read_text(encoding="utf-8-sig")
        cls.endpoints = (ROOT / "src/Production/Web/ProductionWorkspaceEndpoints.cs").read_text(encoding="utf-8")
        cls.history_service = (ROOT / "src/Production/Application/ProductionGenerationHistoryService.cs").read_text(encoding="utf-8")
        cls.service_registration = (ROOT / "src/Production/Persistence/ProductionPersistenceServiceCollectionExtensions.cs").read_text(encoding="utf-8")
        cls.execution_service = (ROOT / "src/Production/Application/ProductionGenerationExecutionService.cs").read_text(encoding="utf-8")
        cls.execution_tests = (ROOT / "Tests/ProductionGenerationExecutionTests.cs").read_text(encoding="utf-8")
        cls.http_tests = (ROOT / "Tests/ProductionWorkspaceHttpTests.cs").read_text(encoding="utf-8")

    def test_workspace_page_preserves_host_installation_and_login_guards(self):
        self.assertIn('if (!Program.ServerSettings.IsInstalled)', self.page)
        self.assertIn('pageModel.IsLoginEnabled && pageModel.User is null', self.page)
        self.assertIn('href="/Text2Image"', self.page)
        self.assertIn('js/production/workspace.js', self.page)
        self.assertIn('css/production-workspace.css', self.page)

    def test_generation_navigation_exposes_separate_project_workspace(self):
        self.assertIn('href="Production"', self.navigation)
        self.assertIn('id="productionworkspacetablink"', self.navigation)
        self.assertIn('id="text2imagetabbutton"', self.navigation)

    def test_workspace_exposes_create_list_detail_edit_and_lifecycle_controls(self):
        for element_id in (
            "create_project_form", "project_list", "project_filter", "project_detail",
            "edit_project_form", "archive_project_button", "restore_project_button",
            "scene_list", "refresh_projects",
        ):
            with self.subTest(element_id=element_id):
                self.assertIn(f'id="{element_id}"', self.page)

    def test_client_uses_versioned_api_and_recovers_from_stale_writes(self):
        for contract in (
            'const apiBase = "/api/production/projects"',
            'method: "POST"',
            'method: "PUT"',
            '"If-Match": String(project.version)',
            'project.concurrency_conflict',
            'await loadProjects(project.id)',
            'async function archiveProject()',
            '"/archive"',
            'async function restoreProject()',
            '"/restore"',
            'project.canRestore',
        ):
            with self.subTest(contract=contract):
                self.assertIn(contract, self.script)

    def test_client_avoids_html_string_injection_and_handles_empty_and_error_states(self):
        self.assertNotIn("innerHTML", self.script)
        self.assertIn("textContent", self.script)
        self.assertIn("No projects yet.", self.script)
        self.assertIn("Unable to load project workspaces.", self.script)
        self.assertIn('role="status"', self.page)
        self.assertIn('aria-live="polite"', self.page)

    def test_archive_confirmation_explicitly_preserves_production_records(self):
        self.assertIn("Its scenes, assets and generation history will be retained.", self.script)
        self.assertIn("archive_project_button", self.page)
        self.assertIn('"/{projectId}/archive"', self.endpoints)
        self.assertIn('"/{projectId}/restore"', self.endpoints)
        self.assertIn('group.MapPost("/{projectId}/restore", RestoreAsync)', self.endpoints)
        self.assertNotIn('"/{projectId}/activate"', self.endpoints)
        self.assertNotIn("activate_project_button", self.page)

    def test_workspace_geometry_is_rounded_responsive_and_reduced_motion_aware(self):
        self.assertIn("--pw-radius: 1rem", self.styles)
        self.assertIn("border-radius: 999px", self.styles)
        self.assertIn("border-radius: .9rem", self.styles)
        self.assertIn("@media (max-width: 680px)", self.styles)
        self.assertIn("@media (prefers-reduced-motion: reduce)", self.styles)
        self.assertNotRegex(self.styles, r"border-radius\s*:\s*0(?:px|rem|em)?\s*[;}]")

    def test_project_workspace_endpoints_keep_explicit_project_identity_and_version_checks(self):
        self.assertIn('endpoints.MapGroup("/api/production/projects")', self.endpoints)
        self.assertIn('TryParseId(projectId, out ProjectId id)', self.endpoints)
        self.assertIn('TryGetVersion(httpRequest, request.Version, out long version)', self.endpoints)
        self.assertIn('Results.Conflict(new { code = "project.concurrency_conflict"', self.endpoints)

    def test_project_restore_requires_persisted_snapshot_and_preserves_nested_states(self):
        domain = (ROOT / "src/Production/Domain/ProductionProject.cs").read_text(encoding="utf-8")
        scene = (ROOT / "src/Production/Domain/ProductionScene.cs").read_text(encoding="utf-8")
        shot = (ROOT / "src/Production/Domain/ProductionShot.cs").read_text(encoding="utf-8")
        persistence = (ROOT / "src/Production/Persistence/ProductionProjectRepository.cs").read_text(encoding="utf-8")
        self.assertIn("public bool CanRestore => Status == ProjectStatus.Archived && StatusBeforeArchive.HasValue", domain)
        self.assertIn('"project.restore.unavailable"', domain)
        self.assertIn("StatusBeforeProjectArchive = Status", scene)
        self.assertIn("StatusBeforeProjectArchive = Status", shot)
        self.assertIn("CurrentSchemaVersion = 3", persistence)
        self.assertIn("RestoreLegacyArchived()", persistence)
        self.assertIn("StatusBeforeProjectArchive = scene.StatusBeforeProjectArchive", persistence)
        self.assertIn("StatusBeforeProjectArchive = shot.StatusBeforeProjectArchive", persistence)


    def test_scene_and_shot_routes_are_project_scoped_and_versioned(self):
        for route in (
            'MapPost("/{projectId}/scenes", CreateSceneAsync)',
            'MapPut("/{projectId}/scenes/{sceneId}", UpdateSceneAsync)',
            'MapPost("/{projectId}/scenes/{sceneId}/move", MoveSceneAsync)',
            'MapPost("/{projectId}/scenes/{sceneId}/archive", ArchiveSceneAsync)',
            'MapPost("/{projectId}/scenes/{sceneId}/shots", CreateShotAsync)',
            'MapPut("/{projectId}/scenes/{sceneId}/shots/{shotId}", UpdateShotAsync)',
            'MapPost("/{projectId}/scenes/{sceneId}/shots/{shotId}/move", MoveShotAsync)',
            'MapPost("/{projectId}/scenes/{sceneId}/shots/{shotId}/archive", ArchiveShotAsync)',
        ):
            with self.subTest(route=route):
                self.assertIn(route, self.endpoints)
        self.assertIn('TryGetVersion(httpRequest, request.Version, out long version)', self.endpoints)
        self.assertIn('new SceneSummary(scene.Id.ToString(), scene.Name, scene.Description', self.endpoints)
        self.assertIn('new ShotSummary(shot.Id.ToString(), shot.Name, shot.CreativeBrief', self.endpoints)

    def test_generation_api_tracks_jobs_and_associates_outputs_with_originating_shots(self):
        domain = (ROOT / "src/Production/Domain/ProductionProject.cs").read_text(encoding="utf-8")
        service = (ROOT / "src/Production/Application/ProductionGenerationService.cs").read_text(encoding="utf-8")
        for route in (
            'MapPost("/{projectId}/assets", RegisterOutputAssetAsync)',
            'MapPost("/{projectId}/generation-jobs", CreateGenerationJobAsync)',
            'MapGet("/{projectId}/generation-jobs/{jobId}", GetGenerationJobAsync)',
            'MapPost("/{projectId}/generation-jobs/{jobId}/dispatch", SetDispatchReferenceAsync)',
            'MapPost("/{projectId}/generation-jobs/{jobId}/start", StartGenerationJobAsync)',
            'MapPost("/{projectId}/generation-jobs/{jobId}/progress", ReportGenerationProgressAsync)',
            'MapPost("/{projectId}/generation-jobs/{jobId}/complete", CompleteGenerationJobAsync)',
            'MapPost("/{projectId}/generation-jobs/{jobId}/fail", FailGenerationJobAsync)',
            'MapPost("/{projectId}/generation-jobs/{jobId}/cancel", CancelGenerationJobAsync)',
        ):
            with self.subTest(route=route):
                self.assertIn(route, self.endpoints)
        self.assertIn("RegisterOutputAssetAsync", service)
        self.assertIn("associatedShot.AttachAsset", domain)
        self.assertIn("ShotAssetUsage.Output", domain)
        self.assertIn("SourceGenerationJobId", domain)
        persistence = (ROOT / "src/Production/Persistence/ProductionProjectRepository.cs").read_text(encoding="utf-8")
        self.assertIn("SourceGenerationJobId", persistence)
        self.assertIn("CurrentSchemaVersion = 3", persistence)
        self.assertIn("TryGetVersion(httpRequest, null, out long version)", self.endpoints)
        self.assertIn("project.concurrency_conflict", self.endpoints)

    def test_generation_history_is_project_scoped_and_links_back_to_originating_shots(self):
        for element_id in ("generation_history_heading", "generation_history_count", "generation_history_list"):
            self.assertIn(f'id="{element_id}"', self.page)
        self.assertIn("renderGenerationHistory(details.generationJobs)", self.script)
        self.assertIn('state.selectedShotId = job.shotId', self.script)
        self.assertIn("GenerationJobSummary[] GenerationJobs", self.endpoints)
        self.assertIn("OrderByDescending(job => job.CreatedUtc)", self.endpoints)
        self.assertIn(".production-generation-job:hover", self.styles)
        self.assertIn(".production-history-open-shot:hover", self.styles)
        self.assertIn("@media (prefers-reduced-motion: reduce)", self.styles)

    def test_project_asset_library_lists_previews_filters_and_imports_media(self):
        for element_id in ("asset_library_heading", "asset_library_count", "asset_filter", "asset_upload_input", "asset_library_list"):
            with self.subTest(element_id=element_id):
                self.assertIn(f'id="{element_id}"', self.page)
        for contract in (
            "ProjectAssetSummary[] Assets",
            "record.Project.Assets.OrderByDescending(asset => asset.CreatedUtc)",
            "string ContentUrl",
            "renderAssetLibrary(details.assets, archived)",
            "async function uploadProjectAsset(file)",
            'form.append("file", file, file.name)',
            '"If-Match": String(project.version)',
            'video.controls = true',
            'image.loading = "lazy"',
            'byId("asset_filter").addEventListener("input"',
        ):
            with self.subTest(contract=contract):
                self.assertIn(contract, self.endpoints + self.script)
        self.assertIn('MapPost("/{projectId}/media", ImportMediaAsync)', self.endpoints)
        self.assertIn(".production-asset-card:hover", self.styles)
        self.assertIn(".production-asset-grid", self.styles)
        self.assertIn("@media (max-width: 680px)", self.styles)

    def test_asset_lifecycle_detects_duplicates_and_blocks_referenced_deletion(self):
        domain = (ROOT / "src/Production/Domain/ProductionProject.cs").read_text(encoding="utf-8")
        asset_service = (ROOT / "src/Production/Application/ProductionAssetService.cs").read_text(encoding="utf-8")
        workspace_service = (ROOT / "src/Production/Application/ProductionWorkspaceService.cs").read_text(encoding="utf-8")
        for contract in (
            'MapGet("/{projectId}/assets", ListAssetsAsync)',
            'MapGet("/{projectId}/assets/duplicates", FindDuplicateAssetsAsync)',
            'MapDelete("/{projectId}/assets/{assetId}", RemoveAssetAsync)',
            'MapDelete("/{projectId}/scenes/{sceneId}/shots/{shotId}/assets/{assetId}", DetachShotAssetAsync)',
            'project.asset.in_use',
            'TryGetVersion(httpRequest, null, out long version)',
        ):
            with self.subTest(contract=contract):
                self.assertIn(contract, self.endpoints)
        self.assertIn("retainedByGeneration", domain)
        self.assertIn("attachedToShot", domain)
        self.assertIn("FindDuplicatesAsync", asset_service)
        self.assertIn("record.Version != expectedVersion", asset_service)
        self.assertIn("DetachAssetAsync", workspace_service)
        self.assertIn("Duplicate content", self.script)
        self.assertIn("removeProjectAsset", self.script)
        self.assertIn("sourceGenerationJobId", self.script)
        self.assertIn("detachShotAsset", self.script)
        self.assertIn("production-asset-reference", self.script)
        self.assertIn("ShotAssetSummary[] Assets", self.endpoints)
        self.assertIn("AssetRemovalRejectsShotAndGenerationReferences", (ROOT / "Tests/ProductionDomainTests.cs").read_text(encoding="utf-8"))
        self.assertIn("AssetLibraryListsDuplicatesAndDeletesOnlyUnreferencedMedia", self.http_tests)

    def test_portable_production_archive_round_trips_metadata_and_validates_media(self):
        archive = (ROOT / "src/Production/Persistence/ProductionArchiveService.cs").read_text(encoding="utf-8")
        for route in (
            'group.MapGet("/{projectId}/export", ExportArchiveAsync)',
            'group.MapPost("/import", ImportArchiveAsync)',
        ):
            self.assertIn(route, self.endpoints)
        for contract in (
            "CurrentFormatVersion = 1",
            "MaximumArchiveLength = 2L * 1024 * 1024 * 1024",
            "MaximumManifestLength = 16L * 1024 * 1024",
            "ProductionProjectDocumentMapper.FromDomain",
            "ProductionProjectDocumentMapper.ToDomain",
            "archive.asset_integrity_failed",
            "archive.entry_duplicate",
            "archive.unexpected_entry",
            "project.duplicate",
            "_mediaStorage.StoreAsync",
            "_mediaStorage.DeleteAsync",
        ):
            with self.subTest(contract=contract):
                self.assertIn(contract, archive)
        registrations = (ROOT / "src/Production/Persistence/ProductionPersistenceServiceCollectionExtensions.cs").read_text(encoding="utf-8")
        self.assertEqual(registrations.count("AddSingleton<ProductionArchiveService>"), 2)
        self.assertIn('id="production_import_input"', self.page)
        self.assertIn('id="export_project_button"', self.page)
        self.assertIn("async function importProductionArchive(file)", self.script)
        self.assertIn("function exportSelectedProduction()", self.script)
        self.assertIn("ProductionArchiveTests", (ROOT / "Tests/ProductionArchiveTests.cs").read_text(encoding="utf-8"))
        self.assertIn("PRODUCTION_ARCHIVE.md", (ROOT / "docs/PRODUCTION_WORKSPACE.md").read_text(encoding="utf-8"))

    def test_hierarchy_interface_connects_scene_and_shot_authoring(self):
        for element_id in (
            "create_scene_form", "scene_list", "scene_workspace", "edit_scene_form",
            "create_shot_form", "shot_list", "edit_shot_form", "edit_shot_brief",
            "edit_shot_prompt", "edit_shot_negative_prompt", "edit_shot_duration", "back_to_projects",
            "production_projects_panel", "production_create_panel", "production_workspace_grid",
        ):
            with self.subTest(element_id=element_id):
                self.assertIn(f'id="{element_id}"', self.page)
        for behavior in (
            "async function moveScene(scene, order)",
            "async function moveShot(shot, order)",
            '"/archive"',
            "clearDuration: durationValue === \"\"",
            "project.concurrency_conflict",
        ):
            with self.subTest(behavior=behavior):
                self.assertIn(behavior, self.script)
        self.assertIn(".production-shot-card:hover", self.styles)
        self.assertIn(".production-scene-row:hover", self.styles)
        self.assertIn(".production-shot-editor", self.styles)
        self.assertIn(".production-workspace-grid.has-selected-project", self.styles)
        self.assertIn(".production-shot-card:hover", self.styles)
        self.assertIn(".production-scene-row:hover", self.styles)
        self.assertIn("@media (prefers-reduced-motion: reduce)", self.styles)
        self.assertIn('byId("back_to_projects").addEventListener("click"', self.script)

    def test_generation_output_ingestion_is_bounded_and_never_silently_drops_outputs(self):
        for contract in (
            "Channel.CreateBounded<WorkItem>",
            "MaximumQueuedWorkItems = 2",
            "BoundedChannelFullMode.Wait",
            "WriteAsync(new(null, outputIdentity, bytes, fileName))",
            "lock (_queueGate)",
            "RecordWorkerFailure(exception)",
            'generation.output.none',
        ):
            with self.subTest(execution_contract=contract):
                self.assertIn(contract, self.execution_service)
        self.assertIn("BoundedOutputQueueAppliesBackpressureWithoutDroppingFinalOutputs", self.execution_tests)
        self.assertIn("CompletingWithoutARegisteredOutputFailsTheJobAndPropagatesAnError", self.execution_tests)
        self.assertIn("outputCount = 12", self.execution_tests)

    def test_real_http_host_covers_generation_history_and_durable_restart(self):
        for contract in (
            "GenerationHistoryRoutesFilterByStatusAndSearchAndRemainProjectScoped",
            "ProductionHierarchySurvivesHttpHostRestartWithDurableLiteDb",
            "AddProductionPersistence(dataDirectory)",
            "AddSingleton<ProductionGenerationHistoryService>()",
            "generation.status.invalid",
            "generation.page.invalid",
            "project.concurrency_conflict",
            "persistedJob.GetProperty(\"shotId\")",
            "generation-jobs?sceneId=",
        ):
            with self.subTest(contract=contract):
                self.assertIn(contract, self.http_tests)

    def test_generation_history_supports_project_scoped_queries_and_workspace_filters(self):
        for contract in (
            'MapGet("/{projectId}/generation-jobs", ListGenerationJobsAsync)',
            'sceneId', 'shotId', 'generation.status.invalid', 'generation.search.too_long',
            'generation.page.invalid', 'GenerationJobPage',
        ):
            with self.subTest(contract=contract):
                self.assertIn(contract, self.endpoints)
        for contract in ("OrderByDescending(job => job.CreatedUtc)", "StringComparison.OrdinalIgnoreCase",
                         "query.SceneId", "query.ShotId", "query.Status", "query.Offset", "query.Limit"):
            with self.subTest(history_service_contract=contract):
                self.assertIn(contract, self.history_service)
        for element_id in ("generation_history_search", "generation_history_status",
                           "generation_history_scene", "generation_history_shot"):
            with self.subTest(element_id=element_id):
                self.assertIn(f'id="{element_id}"', self.page)
                self.assertIn(element_id, self.script)
        self.assertIn("No generation jobs match these filters.", self.script)
        self.assertIn('encodeURIComponent(projectId) + "/generation-jobs?"', self.script)
        self.assertIn('params.set("sceneId", sceneId)', self.script)
        self.assertIn('params.set("shotId", shotId)', self.script)
        self.assertIn("state.historyOffset = state.historyJobs.length", self.script)
        self.assertIn("generation_history_load_more", self.script)
        self.assertIn("state.historyRequest", self.script)
        self.assertIn("populateGenerationHistoryFilters(details.scenes)", self.script)
        self.assertIn("ProductionGenerationHistoryService history", self.endpoints)
        self.assertIn("history.ListAsync(id", self.endpoints)
        self.assertIn("IProductionProjectRepository", self.history_service)
        self.assertIn("GetVersionedAsync(projectId, cancellationToken)", self.history_service)
        self.assertEqual(self.service_registration.count("AddSingleton<ProductionGenerationHistoryService>()"), 2)

    def test_tool_only_object_builder_outputs_create_production_jobs(self):
        engine = (ROOT / "src/Text2Image/T2IEngine.cs").read_text(encoding="utf-8")
        for contract in (
            'ProductionGenerationContext.TryRead(user_input.ExtraMeta, out ProductionGenerationContext toolContext)',
            'BeginProductionExecutionAsync(user_input, toolContext, "pas.object-builder"',
            "toolExecution.CompleteAsync(CancellationToken.None)",
            'toolExecution.FailAsync("generation.tool_failed"',
            "backend.Backend.HandlerTypeData.ID,",
            "productionExecution.QueueOutput(",
            "if (productionExecution is not null && img.IsReal && img.File?.RawData is not null && img.File.Type is not null)\n                    {",
            "if (productionExecution is null && ProductionGenerationContext.TryRead(user_input.ExtraMeta, out ProductionGenerationContext productionContext))",
        ):
            with self.subTest(contract=contract):
                self.assertIn(contract, engine)
        self.assertIn("pas.object-builder", (ROOT / "docs/PRODUCTION_WORKSPACE.md").read_text(encoding="utf-8"))

    def test_generation_handoff_is_consumed_by_the_real_parameter_payload_builder(self):
        params = (ROOT / "src/wwwroot/js/genpage/gentab/params.js").read_text(encoding="utf-8")
        bridge = (ROOT / "src/wwwroot/js/production/generation-bridge.js").read_text(encoding="utf-8")
        for contract in (
            "const productionContext = window.PASProductionGenerationContext;",
            "extraMetadata.pas_production_project_id = String(productionContext.projectId);",
            "extraMetadata.pas_production_scene_id = String(productionContext.sceneId);",
            "extraMetadata.pas_production_shot_id = String(productionContext.shotId);",
        ):
            with self.subTest(contract=contract):
                self.assertIn(contract, params)
        self.assertIn("window.PASProductionGenerationContext={projectId:", bridge)
        self.assertIn("window.PASProductionGenerationContext=null", bridge)
        self.assertNotIn("GenerateHandler.prototype.getGenInput", bridge)
        generation_page = (ROOT / "src/Pages/Text2Image.cshtml").read_text(encoding="utf-8-sig")
        self.assertIn('js/production/generation-bridge.js?vary=', generation_page)

    def test_startup_media_recovery_reclaims_only_stale_managed_upload_temps(self):
        inventory = (ROOT / "src/Production/Application/IProductionMediaInventory.cs").read_text(encoding="utf-8")
        storage = (ROOT / "src/Production/Persistence/FileProductionMediaStorage.cs").read_text(encoding="utf-8")
        recovery = (ROOT / "src/Production/Application/ProductionMediaRecoveryService.cs").read_text(encoding="utf-8")
        tests = (ROOT / "Tests/ProductionMediaStorageTests.cs").read_text(encoding="utf-8")
        for contract in (
            "CleanupTemporaryFilesAsync",
            "IsManagedTemporaryFileName",
            'name.EndsWith(".tmp", StringComparison.Ordinal)',
            "FileShare.None",
            "temporary.DeletedFiles",
            "temporary.FailedFiles",
        ):
            with self.subTest(cleanup_contract=contract):
                self.assertIn(contract, inventory + storage + recovery)
        self.assertIn("TemporaryCleanupRetainsRecentAndActivelyLockedUploads", tests)
        self.assertIn("StartupMediaRecoveryDeletesOnlyAgedUnreferencedFiles", tests)
        self.assertIn("same grace period", (ROOT / "docs/PRODUCTION_PERSISTENCE.md").read_text(encoding="utf-8"))

    def test_media_storage_reports_disk_full_separately_and_returns_http_507(self):
        storage = (ROOT / "src/Production/Persistence/FileProductionMediaStorage.cs").read_text(encoding="utf-8")
        storage_tests = (ROOT / "Tests/ProductionMediaStorageTests.cs").read_text(encoding="utf-8")
        for contract in (
            'media.storage.disk_full',
            'media.storage.write_failed',
            'media.stream.read_failed',
            'nativeCode is 28 or 39 or 112',
            "TryDeleteTemporaryFile(temporaryPath)",
            "Free disk space on the PAS data volume",
        ):
            with self.subTest(storage_contract=contract):
                self.assertIn(contract, storage)
        self.assertIn("StatusCodes.Status507InsufficientStorage", self.endpoints)
        self.assertIn("media.upload_buffer.unavailable", self.endpoints)
        self.assertIn("archive.spool.unavailable", self.endpoints)
        self.assertIn("media.storage.write_failed", self.endpoints)
        self.assertIn("StatusCodes.Status500InternalServerError", self.endpoints)
        self.assertIn("StorageWriteFailureMapsKnownDiskFullCodesToInsufficientStorage", storage_tests)
        self.assertIn("SourceReadFailureIsNotMisreportedAsStorageDiskFull", storage_tests)
        self.assertIn("Disk-full write failures", (ROOT / "docs/PRODUCTION_PERSISTENCE.md").read_text(encoding="utf-8"))

    def test_asset_integrity_inspection_is_read_only_project_scoped_and_visible(self):
        integrity_service = (ROOT / "src/Production/Application/ProductionAssetIntegrityService.cs").read_text(encoding="utf-8")
        integrity_reader = (ROOT / "src/Production/Application/IProductionMediaIntegrityReader.cs").read_text(encoding="utf-8")
        for contract in (
            'MapGet("/{projectId}/assets/integrity", InspectAssetIntegrityAsync)',
            "ProductionAssetIntegrityReport",
            "InspectProjectAsync(id, cancellationToken)",
        ):
            with self.subTest(endpoint_contract=contract):
                self.assertIn(contract, self.endpoints)
        for status in ("Healthy", "Missing", "Unreadable", "InvalidFormat", "HashMismatch", "MetadataMismatch"):
            with self.subTest(status=status):
                self.assertIn(status, integrity_reader)
                self.assertIn(status, integrity_service)
        for element_id in ("verify_asset_integrity", "asset_integrity_hint"):
            with self.subTest(element_id=element_id):
                self.assertIn(f'id="{element_id}"', self.page)
                self.assertIn(element_id, self.script)
        self.assertIn("integrityByAsset", self.script)
        self.assertIn("Media verification reads every registered file", self.script)
        self.assertIn("IProductionMediaIntegrityReader", self.service_registration)
        self.assertEqual(self.service_registration.count("AddSingleton<ProductionAssetIntegrityService>()"), 2)
        self.assertIn("InspectionDetectsHealthyTamperedInvalidAndMissingMediaWithoutMutatingProject",
                      (ROOT / "Tests/ProductionAssetIntegrityTests.cs").read_text(encoding="utf-8"))

if __name__ == "__main__":
    unittest.main()
