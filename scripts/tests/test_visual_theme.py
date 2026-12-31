from pathlib import Path
import unittest


ROOT = Path(__file__).resolve().parents[2]


class VisualThemeContractTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.web_server = (ROOT / "src/Core/WebServer.cs").read_text(encoding="utf-8-sig")
        cls.layout = (ROOT / "src/Pages/Shared/_Layout.cshtml").read_text(encoding="utf-8-sig")
        cls.theme = (ROOT / "src/wwwroot/css/themes/pas_void.css").read_text(encoding="utf-8")
        cls.text2image = (ROOT / "src/Pages/Text2Image.cshtml").read_text(encoding="utf-8-sig")
        cls.generate_tab = (ROOT / "src/Pages/_Generate/GenerateTab.cshtml").read_text(encoding="utf-8-sig")

    def test_void_theme_is_registered_without_removing_existing_themes(self):
        self.assertIn('RegisterTheme(new("pas_void", "Void (Monochrome Dark)"', self.web_server)
        self.assertIn('"css/themes/modern.css", "css/themes/pas_void.css"', self.web_server)
        self.assertIn('RegisterTheme(new("modern_dark"', self.web_server)
        self.assertIn('RegisterTheme(new("modern_light"', self.web_server)

    def test_void_is_default_but_existing_user_selection_still_wins(self):
        self.assertIn('string themeId = "pas_void";', self.layout)
        self.assertIn('ViewData["theme_override"]', self.layout)
        self.assertIn('Request.Cookies.TryGetValue("sui_theme_id"', self.layout)
        self.assertIn('data-theme="@theme.ID"', self.layout)
        self.assertIn('theme.CSSPaths', self.layout)

    def test_theme_override_and_cookie_keep_their_precedence(self):
        default_position = self.layout.index('string themeId = "pas_void";')
        override_position = self.layout.index('ViewData["theme_override"]')
        cookie_position = self.layout.index('TryGetValue("sui_theme_id"')
        self.assertLess(default_position, override_position)
        self.assertLess(override_position, cookie_position)
        self.assertIn('data-color-scheme="@(theme.IsDark ? "dark" : "light")"', self.layout)

    def test_every_existing_builtin_theme_remains_registered(self):
        theme_ids = (
            "modern_dark", "modern_light", "solarized", "dark_dreams",
            "gravity_blue", "cyber_swarm", "punked", "eyesear_white",
            "swarmpunk", "beweish", "ctp_mocha", "ctp_macchiato",
            "ctp_frappe", "ctp_latte",
        )
        for theme_id in theme_ids:
            with self.subTest(theme_id=theme_id):
                self.assertIn(f'RegisterTheme(new("{theme_id}"', self.web_server)

    def test_theme_exposes_semantic_tokens_and_maps_legacy_contract(self):
        for token in (
            "--surface-canvas", "--surface-primary", "--surface-secondary",
            "--content-primary", "--content-secondary", "--border-subtle",
            "--border-default", "--focus-ring", "--state-success",
            "--state-warning", "--state-danger", "--space-4", "--radius-lg",
            "--motion-standard", "--background:", "--text:", "--emphasis:",
        ):
            with self.subTest(token=token):
                self.assertIn(token, self.theme)

    def test_theme_includes_responsive_focus_and_reduced_motion_rules(self):
        self.assertIn(":focus-visible", self.theme)
        self.assertIn("@media (max-width: 760px)", self.theme)
        self.assertIn("@media (prefers-reduced-motion: reduce)", self.theme)
        self.assertIn("transition-duration: 0.01ms !important", self.theme)

    def test_theme_keeps_existing_generation_surface_styling_in_scope(self):
        for selector in (".nav-tabs", ".input-group", ".basic-button", ".splitter-bar"):
            with self.subTest(selector=selector):
                self.assertIn(selector, self.theme)

    def test_generation_controls_use_shared_spacing_typography_and_control_tokens(self):
        for token in (
            "--font-size-caption", "--font-size-body", "--font-size-section",
            "--font-size-title", "--font-line-height", "--control-height",
            "--control-padding-inline", "--border-width",
        ):
            with self.subTest(token=token):
                self.assertIn(token, self.theme)

    def test_generation_workspace_shared_components_are_normalized(self):
        for selector in (
            "#Text2Image .nav-tabs", "#Text2Image .input-group.input-group-open",
            "#Text2Image .auto-input-name", "#Text2Image .generate-button",
            "#Text2Image .image-block", "#Text2Image .model-block",
            "#Text2Image .splitter-bar", "#Text2Image .current_image",
        ):
            with self.subTest(selector=selector):
                self.assertIn(selector, self.theme)
        self.assertIn("var(--control-height)", self.theme)
        self.assertIn("var(--radius-sm)", self.theme)
        self.assertIn("var(--motion-fast)", self.theme)
        self.assertIn("Preserve the inherited primary-action sizing and placement.", self.theme)
        generate_rule = self.theme.split(
            'body[data-theme="pas_void"] #Text2Image .generate-button {', 1
        )[1].split("}", 1)[0]
        self.assertNotIn("width:", generate_rule)
        self.assertNotIn("font-size:", generate_rule)

    def test_extension_tabs_use_responsive_shared_navigation_styles(self):
        for selector in (
            "#toptablist", "#toptablist > .nav-item",
            "#toptablist > .nav-item > .nav-link",
            "#toptablist > .nav-item > .nav-link:focus-visible",
            ".tab-content > .tab-pane",
        ):
            with self.subTest(selector=selector):
                self.assertIn(selector, self.theme)
        self.assertIn("overflow-x: auto", self.theme)
        self.assertIn("white-space: nowrap", self.theme)
        self.assertIn("overscroll-behavior-inline: contain", self.theme)

    def test_host_keeps_extension_tab_insertion_points_available(self):
        self.assertIn("@WebServer.T2ITabHeader", self.text2image)
        self.assertIn("@WebServer.T2ITabBody", self.text2image)
        self.assertIn('id="toptablist"', self.text2image)
        self.assertIn('class="tab-content tab-hundred"', self.text2image)

    def test_backend_health_and_notification_surfaces_use_semantic_states(self):
        for token in (
            "--state-success-border", "--state-warning-border", "--state-danger-border",
            "--state-success-surface", "--state-warning-surface", "--state-danger-surface",
            "--backend-running: var(--state-success-border)",
            "--backend-errored: var(--state-danger-border)",
            "--status-bar-warn-color-start-end: var(--state-warning)",
            "--status-bar-error-color-start-end: var(--state-danger)",
        ):
            with self.subTest(token=token):
                self.assertIn(token, self.theme)

    def test_backend_controls_and_notifications_keep_accessible_interaction_states(self):
        for selector in (
            ".backend-card", ".backend-edit-button", ".backend-delete-button",
            ".backend-save-button", ".top-status-bar", ".center-toast",
            "::selection",
        ):
            with self.subTest(selector=selector):
                self.assertIn(selector, self.theme)
        self.assertIn("cursor: not-allowed", self.theme)
        self.assertIn(".backend-card :is(button, a, input, select, textarea):focus-visible", self.theme)

    def test_reusable_layout_primitives_cover_pages_panels_forms_and_toolbars(self):
        for primitive in (
            ".studio-page", ".studio-page-header", ".studio-toolbar",
            ".studio-panel", ".studio-form-grid", ".studio-responsive-grid",
            ".studio-form-field", ".studio-inline-actions",
        ):
            with self.subTest(primitive=primitive):
                self.assertIn(primitive, self.theme)


    def test_prompt_composer_and_parameter_sidebar_keep_existing_markup_and_receive_theme_styles(self):
        for selector in (
            ".input_filter_container", ".main_inputs_filter", ".clear_input_icon",
            ".advanced_input_checkbox", ".current_image_wrapbox",
            ".current_image_batch_core", ".batch-gear-button", ".sui_popover_model",
            ".batchgear-toggler", ".alt_prompt_region", ".alt_prompt_textboxes",
            ".alt_prompt_textbox", ".alt-text-tokencount-wrapper",
            ".alt-prompt-buttons-wrapper", ".alt-prompt-generate-button",
            ".alt-prompt-center-button", ".alt-interrupt", ".added-image-area",
        ):
            with self.subTest(selector=selector):
                self.assertIn(selector, self.theme)
                self.assertIn(selector.lstrip("."), self.generate_tab)

        for control_id in (
            "main_inputs_filter", "advanced_options_checkbox", "current_image_batch",
            "alt_prompt_textbox", "alt_negativeprompt_textbox", "alt_generate_button",
            "alt_interrupt_button",
        ):
            with self.subTest(control_id=control_id):
                self.assertIn(f'id="{control_id}"', self.generate_tab)

        self.assertIn("doGenerateButton(event)", self.generate_tab)
        self.assertIn("doInterrupt()", self.generate_tab)
        self.assertIn("toggle_advanced()", self.generate_tab)

    def test_generation_popovers_and_image_view_controls_use_semantic_surfaces(self):
        for selector in (
            ".sui_popover_model", ".sui_popover_model_button",
            ".imageview_popup_modal_background", ".image_compare_modal",
            ".imageview_popup_modal_undertext", ".image_fullview_modal_close",
            ".image_fullview_extra_buttons",
        ):
            with self.subTest(selector=selector):
                self.assertIn(selector, self.theme)
                self.assertIn(selector.lstrip("."), self.generate_tab)
        self.assertIn("prefers-reduced-motion: reduce", self.theme)
        self.assertIn("@media (max-width: 760px)", self.theme)


    def test_void_theme_uses_rounded_corners_for_all_major_ui_surfaces(self):
        for token, value in (
            ("--radius-sm: 0.5rem", "--radius-sm"),
            ("--radius-md: 0.75rem", "--radius-md"),
            ("--radius-lg: 1rem", "--radius-lg"),
            ("--radius-xl: 1.25rem", "--radius-xl"),
        ):
            with self.subTest(token=token):
                self.assertIn(token, self.theme)
        for selector in (
            "button", ".btn", ".basic-button", "textarea", "select",
            ".form-control", ".form-select", ".input-group", ".card",
            ".modal-content", ".dropdown-menu", ".popover", ".toast",
            ".backend-card", ".sui_popover_model", ".studio-panel",
            ".image-block", ".model-block", ".batch-gear-button",
        ):
            with self.subTest(selector=selector):
                self.assertIn(selector, self.theme)
        self.assertIn("border-radius: var(--radius-md)", self.theme)
        self.assertIn("border-color: color-mix(in srgb, var(--border-default) 72%, transparent)", self.theme)


    def test_rounded_corner_policy_covers_utility_and_server_ui_components(self):
        for selector in (
            ".alert", ".list-group", ".list-group-item", ".accordion-item",
            ".accordion-button", ".progress", ".progress-bar", ".pagination .page-link",
            ".offcanvas", ".modal-dialog", ".form-floating > .form-control",
            ".input-group > .btn", ".card > .card-header:first-child",
            ".card > .card-footer:last-child",
        ):
            with self.subTest(selector=selector):
                self.assertIn(selector, self.theme)
        self.assertNotIn("overflow: clip", self.theme)


    def test_bootstrap_extension_components_inherit_rounded_void_tokens(self):
        for token in (
            "--bs-border-radius: var(--radius-md)",
            "--bs-border-radius-sm: var(--radius-sm)",
            "--bs-border-radius-lg: var(--radius-lg)",
            "--bs-card-border-radius: var(--radius-lg)",
            "--bs-modal-border-radius: var(--radius-lg)",
            "--bs-dropdown-border-radius: var(--radius-md)",
            "--bs-btn-border-radius: var(--radius-md)",
            "--bs-border-color: var(--border-subtle)",
        ):
            with self.subTest(token=token):
                self.assertIn(token, self.theme)
        for selector in (
            ".nav-pills .nav-link", ".pagination .page-link",
            ".list-group-item", ".accordion-button", ".alert",
            ".offcanvas", ".modal-content", ".dropdown-menu",
            ".popover", ".toast", ".form-control", ".form-select",
        ):
            with self.subTest(selector=selector):
                self.assertIn(selector, self.theme)
        self.assertIn('RegisterTheme(new("pas_void"', self.web_server)


    def test_void_tokens_and_layout_primitives_do_not_leak_into_other_themes(self):
        self.assertIn('html[data-theme="pas_void"] {', self.theme)
        self.assertNotIn(":root {", self.theme)
        self.assertIn('<html data-theme="@theme.ID">', self.layout)
        for selector in (
            'body[data-theme="pas_void"] .studio-page {',
            'body[data-theme="pas_void"] .studio-page-header {',
            'body[data-theme="pas_void"] .studio-toolbar {',
            'body[data-theme="pas_void"] .studio-panel {',
            'body[data-theme="pas_void"] .studio-form-field {',
        ):
            with self.subTest(selector=selector):
                self.assertIn(selector, self.theme)
        self.assertIn('body[data-theme="pas_void"] .studio-toolbar > *', self.theme)


if __name__ == "__main__":
    unittest.main()
