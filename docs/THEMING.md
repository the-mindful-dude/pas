# Theme and visual-system guide

The web application uses the existing WebServer.RegisteredThemes registry. A theme is a registered ID, display name, ordered list of stylesheet paths and a dark/light flag. The shared Razor layout resolves themes in this order:

1. A valid per-request ViewData["theme_override"].
2. A valid sui_theme_id cookie.
3. The built-in pas_void default.

The selected theme is exposed on the document body through data-theme and its color scheme through data-color-scheme. Existing themes and extension-registered themes remain available. Theme selection controls should derive available choices from the registered theme collection.

## Adding a theme

1. Add a stylesheet under src/wwwroot/css/themes/.
2. Register it in WebServer.PreInit() with a unique ID and the correct IsDark value.
3. Include css/themes/modern.css first when the new theme should inherit the shared modern generation layout.
4. Override semantic tokens before adding component-specific selectors.
5. Scope theme-specific component rules under body[data-theme="your_theme_id"] to avoid changing other themes.
6. Add or update a contract test in scripts/tests/test_visual_theme.py.

## Semantic token contract

The Void theme defines tokens in pas_void.css for:

- Surfaces: --surface-canvas, --surface-primary, --surface-secondary, --surface-overlay.
- Content: --content-primary, --content-strong, --content-secondary, --content-muted.
- Borders and interaction: --border-subtle, --border-default, --border-strong, --focus-ring.
- Status: --state-success, --state-warning, --state-danger, --state-info.
- Layout: --space-*, --radius-*, --elevation-panel, --motion-*.

The stylesheet also provides reusable .studio-page, .studio-page-header, .studio-toolbar, .studio-panel, .studio-form-grid, .studio-responsive-grid, .studio-form-field and .studio-inline-actions primitives. These are intended for new production workspace pages and can be adopted incrementally by existing pages without changing their routes or generation behavior.

The stylesheet also maps these tokens onto legacy variables consumed by existing generation pages and extensions. New shared styles should use semantic tokens; retain legacy mappings until all consumers have been migrated. Keep selectors scoped, avoid !important unless overriding a documented legacy rule, preserve visible keyboard focus, and honor prefers-reduced-motion.

## Validation

Run the theme contract tests without .NET, ComfyUI, Python model packages or GPU dependencies:

```bash
python3 -m unittest scripts.tests.test_visual_theme -v
python3 -m unittest discover -s scripts/tests -v
```

## Generation composer and output surfaces

The Void theme also covers the existing generation parameter filter and advanced-options footer, image-batch controls, batch settings popover, prompt/negative-prompt composer, token counters, attachment previews, and full-view/compare controls. These rules are scoped beneath `body[data-theme="pas_void"] #Text2Image`; they do not replace inherited event handlers, IDs, tab markup, or generation layout. Keep these stable selectors as presentation hooks and check the corresponding Razor markup and JavaScript consumer before extending them.

The contract tests load both `Text2Image.cshtml` and `_Generate/GenerateTab.cshtml` to guard the existing prompt, filter, batch, and modal hooks while checking their theme coverage.


## Corner-radius policy

The Void theme does not use square-cornered UI surfaces. The radius scale is intentionally soft (8px, 12px, 16px and 20px) and is applied consistently to controls, form fields, cards, backend status cards, menus, popovers, modals, image/model tiles and the shared `studio-*` primitives. Nested card sections inherit the same rounded treatment. Borders remain low-contrast and restrained; focus indicators remain visible and are not replaced with border-only feedback. Native checkbox, radio and range controls retain their platform interaction shape.


## Bootstrap and extension inheritance

Void defines Bootstrap-compatible radius and border variables in addition to the semantic tokens. This lets extension UI built from Bootstrap buttons, forms, cards, alerts, accordions, pagination, dropdowns, modals and navigation inherit the same rounded geometry and restrained border palette without requiring extension-specific overrides. Keep the existing theme registration and extension CSS loading contract intact.


## Theme isolation

Semantic and Bootstrap compatibility variables are declared on `html[data-theme="pas_void"]`, with the selected theme ID emitted on the document root by the shared layout. This prevents Void's radius, border, surface and color variables from overriding other registered themes. Production `studio-*` layout primitives are likewise scoped to the Void body theme. When adding another theme, define its tokens on its own root selector rather than relying on global defaults.


The shared layout emits the selected theme ID on both the document root and body. Void semantic and Bootstrap tokens are scoped to `html[data-theme="pas_void"]`; shared Void layout primitives and component styles are scoped to the matching body theme. This prevents the default theme from leaking into other registered themes.
