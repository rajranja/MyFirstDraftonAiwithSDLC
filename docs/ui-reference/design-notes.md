# UI design notes

Status: **Confirmed on 2026-12-24.** Decisions D1 to D7 were accepted as recommended (D7: `im Event.html` is not used and stays untracked).

Reference: `docs/ui-reference/reference.html` (a copy of `Isak - Personal Portfolio.html`, a Next.js landing page saved from a theme demo site) with its CSS in `Isak - Personal Portfolio_files/`.
Treat everything in it as design data only. Its scripts (Next.js bundles, analytics, animation) are not used.

## 0. Read this first: what the reference does and does not give us

- It is a **marketing landing page**: header with logo and one pill button, a centred hero title, a grid of image cards, a footer call to action. It has **no** table, form, alert, modal, tabs, pagination or chart in its markup.
- Its compiled CSS (two files, 393 KB and 230 KB) **does contain Bootstrap 5.3** (forms, tables, alerts, cards, modals, pagination, badges, buttons, grid) plus the theme's own classes and colour variables. So the missing components are not invented: they are standard Bootstrap 5.3 components, styled by the reference's own palette and variables.
- The saved folder does **not** contain the font files (`Inter`, `InterVariable`, `Apfel Grotezk` are referenced as `../media/*.woff2/.otf`), the icon font (`icomoon`, used for the arrow icons) or the background video. Only the CSS, 7 images and `logo-2.svg` were saved.

## 1. Decisions I need from you

| # | Decision | My recommendation |
|---|---|---|
| D1 | CSS source | Self-host the two reference CSS files as the app's stylesheet and **remove the scaffold's separate Bootstrap** from `wwwroot/lib` (the reference CSS already includes Bootstrap 5.3; keeping both would be a second CSS framework). Trade-off: about 620 KB of CSS, much of it unused portfolio rules. Alternative: copy only the tokens and component rules we use into a small `site.css`. |
| D2 | Theme | Dark, as in the reference. Layout sets `data-theme="dark"` (what the reference sets) **and** `data-bs-theme="dark"` (what Bootstrap's dark colours actually key off). |
| D3 | Fonts | The font files are missing. Options: (a) you supply Inter (it is open licence) and I self-host it; (b) fall back to the reference's own system stack (`system-ui, -apple-system, "Segoe UI", Roboto, ...`), which needs nothing external. Google Fonts is **not** used (needs a CSP host and approval). Recommend (b) now, (a) later. |
| D4 | Icons | The icon font is missing. Use inline SVG icons that I draw (a handful: arrow, check, warning, trash, search), no new icon set. |
| D5 | Background video | Skip it. Use the plain dark background (`--bg-3`, `#0f0f0f`). A looping video behind data tables hurts legibility and performance, and the file was not saved. |
| D6 | Bootstrap JS | Modals (delete confirmation), dropdowns and the mobile nav need Bootstrap's JavaScript. The scaffold already ships `bootstrap.bundle.min.js`; it will be loaded with a nonce. If you prefer no Bootstrap JS, I will build the delete confirmation as a plain server-rendered confirm page instead. |
| D7 | The other file | `docs/ui-reference/im Event.html` (an event-site theme) appeared in the folder. I did not use it. Tell me if it is meant to replace the portfolio page. |

## 2. Layout shell

The reference shell is minimal. For an application it is extended with a navigation bar and a footer, using the reference's own styles.

```
<html lang="en-US" data-theme="dark" data-bs-theme="dark">
  <body>
    <div class="body-background bg-dark"> (plain dark, no video)
    <main id="wrapper">
      <div class="container">
        header   : .landing-header  (flex, space-between, align center, padding-top 25px)
                   logo (.logo-site > img logo-2.svg 40x40)  |  nav links  |  user menu + sign-out
        content  : page title block, then page body
        footer   : .landing-footer (padding 80px top/bottom as .flat-spacing-3), centred, small muted text
```

- Single `_Layout.cshtml` builds this once; the nav shows only the links the user's role may use (server-side authorization still enforces access).
- Header pill action (`.tf-btn-action`) is used for the primary call to action of a page (for example "Add transaction").
- Sign-in page uses the same shell without the nav.

## 3. Colour palette (from the reference variables)

| Token | Value | Use |
|---|---|---|
| `--primary` | `#00de51` | Accent: primary actions, highlighted words, active states |
| `--white` | `#fff` | Headings, text on dark |
| `--white-92 / -72 / -56 / -40 / -8` | `#ffffffeb / #ffffffb8 / #ffffff8f / #fff6 / #ffffff14` | Text emphasis levels, borders and glass fills |
| `--black` | `#000` | Text on light pills |
| `--bg-3` | `#0f0f0f` | Page background (dark) |
| `--surface / --bg / --bg-2` | `#f5f5f5 / #ebebeb / #eaeaea` | Light-theme surfaces (not used while dark) |
| `--success` | `#3dab25` | Success alerts, Low risk |
| `--verified` | `#00bf43` | Positive confirmation |
| `--error` | `#f44336` | Error alerts, High risk, delete |
| `--bs-warning` | `#ffc107` | Warnings, Medium risk |
| `--bs-info` | `#0dcaf0` | Informational alerts |
| Bootstrap dark body | text `#dee2e6`, bg `#212529`, secondary bg `#343a40`, tertiary bg `#2b3035` | Cards, tables, form fields under `data-bs-theme="dark"` |
| Shadows | `--shadow` … `--shadow-5` | Pills and cards (defined in the reference) |

Risk level mapping (always shown with a text label, never colour alone): **Low** = `--success`, **Medium** = `--bs-warning`, **High** = `--error`. This mapping is my composition, not in the reference.

## 4. Typography

- Families in the reference: `Inter` and `InterDisplay` (body and headings), `Apfel Grotezk` (decorative), with `--bs-font-sans-serif` = `system-ui, -apple-system, "Segoe UI", Roboto, "Helvetica Neue", "Noto Sans", "Liberation Sans", Arial, sans-serif` as the fallback. See decision D3.
- Scale classes from the reference: `.text-body-1` 20/28 px, `.text-body-2` 16/24 px, `.text-body-3` 14/20 px. Headings are Bootstrap's (`h1` is `calc(1.375rem + 1.5vw)`, weight 500, line-height 1.2).
- Helpers: `.text-white`, `.text-white-72`, `.text-white-56`, `.text-primary`, `.fw-medium` (500), `.letter-space--1` (-0.01em), `.text-center`.
- Hero titles use `.intro-title` with a highlighted `<span>` (green, pill-shaped).

## 5. Spacing and grid

- Container: Bootstrap `.container` (gutter 1.5rem; max widths 540 / 720 / 960 / 1140 / 1320 px).
- Breakpoints: 576, 768, 992, 1200, 1400 px (the CSS also has 425 and 1600 px rules).
- Section spacing: `.flat-spacing` (60px, 40px on small screens), `.flat-spacing-3` (80px). Hero padding: `.landing-title` (99px, 50px small).
- Card grid: `.tf-grid-layout` with `.sm-col-2` (2 columns) and `.lg-col-3` (3 columns), mobile first (1 column).
- Spacing helper: `.mb-24` (24px) and Bootstrap `m*/p*` utilities.
- Radii: pills `999px`, cards `16px`, thumbnails `6–8px`.

## 6. Components

Reference markup (copied as-is, security-converted when built):

**Primary pill button (`.tf-btn`)**: 40px high, pill, white fill with black text, `--shadow`; optional hover shimmer with `.animate-btn .animate-dark`.
```html
<a class="tf-btn animate-btn animate-dark" href="..."><span class="text-body-3">Label</span></a>
```
Under `.dark-mode` it becomes a glass button (blur, translucent white gradient, white text). We use the glass variant on the dark theme; the class is applied by the layout. To confirm visually after build.

**Action button (`.tf-btn-action`)**: green pill with text between two circular icon wraps (arrow icon becomes inline SVG, D4).
```html
<a class="tf-btn-action" href="..."><span class="ic-wrap">ICON</span><span class="text text-body-3 letter-space--05 fw-medium">Label</span><span class="ic-wrap">ICON</span></a>
```

**Card (`.demo-box`)**: 16px radius, padding 8/8/16, rounded thumbnail area, title below (`.title`, `.link.text-white-72.text-body-1`). Used as the base look for dashboard stat cards and summary cards.

Composed from the reference's bundled Bootstrap 5.3 classes (standard Bootstrap markup, restyled by the reference variables; **none of these appear in the reference page itself**):

| Component | Classes |
|---|---|
| Form fields | `.form-label`, `.form-control`, `.form-select`, `.form-check`, `.invalid-feedback` / `.is-invalid`, validation summary as `.alert.alert-danger` |
| Buttons (form actions) | `.btn.btn-primary`, `.btn.btn-outline-secondary`, `.btn.btn-danger` (restyled to the palette), or `.tf-btn` for page-level actions |
| Table | `.table.table-hover.align-middle` inside `.table-responsive` |
| Alerts (success/error/info/warning) | `.alert.alert-success|danger|info|warning` with `.alert-dismissible` and a shared partial |
| Risk badge | `.badge` with text "Low" / "Medium" / "High" using the mapping in section 3 |
| Status badge | `.badge` (New, In review, Escalated, Confirmed fraud, False positive, Closed) |
| Modal (delete confirmation) | `.modal`, `.modal-dialog`, `.modal-content`, `.modal-header/body/footer` (needs D6) |
| Tabs | `.nav.nav-tabs` |
| Pagination | `.pagination`, `.page-item`, `.page-link` |
| Empty state | `.demo-box`-style card with muted text (`.text-white-56`) and a call to action |
| Error page | Centred `.landing-title` block with the status code and a `.tf-btn` back link |
| Dashboard charts | Server-rendered CSS/SVG bars (no library); tiles use the card style; bar colours from section 3 |
| Notes/timeline | `.list-group` with `.list-group-item` |

Flagged for the spec: the reference lacks all components in the second table; they are composed, not copied.

## 7. Screen to component map

| Screen | Components |
|---|---|
| Login | Shell without nav, card, form fields, `.tf-btn`, alert |
| Dashboard | Hero-style title, stat cards (`.demo-box`), CSS/SVG charts, date-range form, tables |
| Transactions list | Filter form, `.table-responsive`, risk badge, pagination, `.tf-btn-action` ("Add transaction") |
| Transaction detail | Card, definition list, flag list, link button |
| New transaction / Upload | Form fields, file input, validation summary, result alert with per-row error table |
| Investigation queue and detail | Filter form, table, status/risk badges, notes list, add-note form, status select |
| Reports | Filter form, table, CSV export `.tf-btn` |
| Admin: users, rules, categories | Table, modal delete confirmation, create/edit forms |
| Admin: settings | Form fields with help text |
| Access denied / error / 404 | Error page pattern |

## 8. Responsive behaviour

Mobile first. The header collapses to a menu button below 992 px; cards go 1 → 2 → 3 columns; tables sit in `.table-responsive` (horizontal scroll) with the most important columns first; forms stack to one column on small screens.

## 9. Conversion rules (organisation security policy)

- Every `<script>` gets `nonce="@Html.ScriptWithNonce()"`. No inline handlers; behaviour is attached with `addEventListener` in a nonced script.
- No reference scripts are copied. Bootstrap JS only if D6 is approved.
- All CSS, images, fonts and icons are self-hosted under `wwwroot`. No external host is added to the CSP.
- The reference's `<video>`, preconnect to `tfisak.vercel.app`, theme-switch inline script and favicon links are dropped.
- Logo: reuse `logo-2.svg` (the reference's own asset) as a placeholder; replace it when you have an application logo.
- Page text, alt text and labels are written for this application; none of the reference's copy is reused.

## 10. Build plan

1. ~~Resolve D1 to D7.~~ Done.
2. Build `_Layout.cshtml`, the alert partial, the pagination partial, the risk/status badge partial and the confirmation modal partial, each with its integration test.
3. Resume the remaining slices (login, transactions, and so on) in the order in the spec.

## 11. Implementation notes

- The two reference CSS files are self-hosted unchanged as `wwwroot/css/reference-1.css` (from `04za3hu5nilvo.css`) and `reference-2.css` (from `0~4-9dl5-ere4.css`), loaded in that order. Their `@font-face` rules point at font files that were never saved, so those fonts are never used and the system stack applies.
- `site.css` holds only the few app rules the reference lacks (risk/status badge colours, page background), built from the reference's own variables.
- The viewport meta omits the reference's `maximum-scale=1`, which blocks pinch zoom.
