# Print Blank Labels — Specification

**Target Rock version:** v17+ · **Status:** Draft

---

## 1. Purpose

A Windows desktop application that reads check-in label definitions from a Rock RMS
server and prints **blank** labels in batches — labels with no attendee attached.
For each field on a label, the operator decides whether the field is hidden,
replaced with a generated **security code**, or replaced with **static text**. A
print job produces *N* sets of labels, each set assigned its own unique code.

Rock's next-gen check-in labels are structured JSON definitions (not ZPL files).
Rock compiles them to ZPL only during a live check-in, resolving each field's value
from the attendee. Because this application prints blanks — and injects its own
per-set values such as unique codes — it fetches the JSON definitions over the API,
presents each label's **fields** for configuration, and **generates the ZPL itself**.

---

## 2. Rock next-gen label model

- **Entity:** Next-gen labels are the `CheckInLabel` model (introduced in Rock
  v16.6). A label's `LabelFormat` is either `Designed = 0` (the JSON designer
  format) or `Zpl = 1` (raw ZPL). `LabelType` indicates its data context
  (`Family=0, Person=1, Attendance=2, Checkout=3, PersonLocation=4`).
- **Definition shape:** A designed label's `Content` is a
  [`DesignedLabelBag`](https://github.com/SparkDevNetwork/Rock/blob/develop/Rock.ViewModels/CheckIn/Labels/DesignedLabelBag.cs):
  `{ Width, Height, Fields[] }` with dimensions in inches. Each field carries
  geometry (`Left`, `Top`, `Width`, `Height`, `RotationAngle`), a `FieldType`, a
  `FieldSubType`, an optional `ConditionalVisibility` rule, and a
  `ConfigurationValues` string dictionary holding the field's type-specific settings.
- **Field types** (`LabelFieldType`):
  `Text = 0, Line = 1, Rectangle = 2, Ellipse = 3, Icon = 4, Image = 5, AttendeePhoto = 6, Barcode = 7`.
- **Rendering is server-internal.** Rock's
  [`ZplLabelRenderer`](https://github.com/SparkDevNetwork/Rock/blob/develop/Rock/CheckIn/v2/Labels/Renderers/ZplLabelRenderer.cs)
  is an internal class invoked only inside the check-in flow; its ZPL output is sent
  straight to the printer. There is no API endpoint that renders an arbitrary label
  to ZPL. The REST API exposes the label **definitions**, not rendered output — so
  this application reproduces the ZPL emission itself (§7). The ZPL contract in §7.1
  is defined by `ZplLabelRenderer` and is the authority for correct output.

---

## 3. Platform & technology

**.NET 8, C#, WPF (MVVM).** Distributed as a single-file self-contained `.exe` for
easy handoff to non-technical church staff.

- Windows-only desktop application targeting Zebra label printers.
- Raw ZPL printing via a TCP socket to `printer:9100` or the Windows raw print
  spooler / a shared printer.
- `HttpClient` + `System.Text.Json` for the Rock REST API (integration is over the
  language-agnostic REST API; no dependency on Rock assemblies).
- The ZPL emission contract is defined in C# by Rock's renderer, so a C#
  implementation can mirror its geometry and font math directly (§7).
- Image rasterization for logos uses in-box WPF imaging
  (`System.Windows.Media.Imaging` / WIC) — no third-party imaging dependency (§7.3).

### 3.1 UI approach

- A **resizable** main window using WPF layout containers (`Grid` / `StackPanel` /
  `DockPanel`) that scales cleanly.
- **Master–detail:** the list of labels queued to print on one side; the selected
  label's fields, configuration, and a live preview on the other.
- Each field renders as a **card** bound to its view-model, showing the behavior
  control (or a disabled "Not supported" state, §6.2) and inline editing of static
  text.
- Grouped, clearly labelled sections for security-code settings, printer target,
  and batch count.
- A consistent, legible light theme with comfortably sized controls. A WPF styling
  toolkit or plain WPF styles/resources may be used.

---

## 4. Architecture

```
┌────────────────────────────────────────────────────────────────┐
│  PrintBlanks (WPF / MVVM, .NET 8)                                │
│                                                                  │
│  RockApiClient ──▶ auth, list labels, fetch definition JSON      │
│        │                                                         │
│        ▼                                                         │
│  LabelModel  ── parse DesignedLabelBag JSON (or raw ZPL)         │
│        │                                                         │
│        ▼                                                         │
│  FieldInventory + BehaviorConfig  ◀── operator UX                │
│   (per field: Hide / Security Code / Static Text / Not supported)│
│        │                                                         │
│        ▼                                                         │
│  SecurityCodeGenerator (random / sequential, prefix, length)     │
│        │                                                         │
│        ▼                                                         │
│  ZplRenderer ── field values supplied by operator configuration  │
│        │                                                         │
│        ├──▶ Labelary preview (POST ZPL → PNG)                    │
│        └──▶ Printer (TCP:9100  |  Windows share)                 │
│                                                                  │
│  Settings/persistence (server, code defaults, printer, …)        │
└────────────────────────────────────────────────────────────────┘
```

---

## 5. Rock integration

### 5.1 Authentication
- `POST /api/Auth/Login` with `{ Username, Password }` establishes an auth cookie
  reused on subsequent requests.
- A **Rock REST API key** (`Authorization-Token` header) is supported as an
  alternative for churches that prefer a service account.
- Credentials are not persisted; server address and username may be remembered.

### 5.2 Fetching labels
- List labels via **`GET /api/CheckInLabels`**. Requests **must send
  `Accept: application/json`** — the API's default XML formatter errors on OData
  `$select` projections, so JSON must be requested explicitly. Each record carries
  `Name`, `LabelFormat`, `LabelType`, `IsSystem`, and the definition in its
  **`Content`** string property. OData query parameters are supported (e.g.
  `?$select=Id,Guid,Name,LabelFormat,LabelType,IsSystem` for a lightweight list).
- Fetch a single label with its `Content` via **`GET /api/CheckInLabels/{id}`**.
- Read `Content` according to `LabelFormat`:
  - **`Designed`** → parse the `DesignedLabelBag` JSON (§6, §7).
  - **`Zpl`** → treat `Content` as raw ZPL and detect field tokens inside
    `^FD…^FS` for configuration (§6.3).
- Legacy pre-next-gen ZPL labels stored as `BinaryFile`s may optionally be supported
  via the raw-ZPL path, for churches not yet migrated.

---

## 6. Field model & operator UX

### 6.1 The behavior selector
Each field card (§3.1) shows a **behavior selector**:

| Selector option | Effect at render time |
|---|---|
| **Hide** | Field produces no content (blank). |
| **Security Code** | Field value = the generated code for the current set (prefix + code). |
| **Static Text** | Field value = operator-entered text, identical on every label. |

Because the field type and data binding are known from the JSON, defaults are set
intelligently (e.g. a detected security-code field defaults to **Security Code**).

### 6.2 Per-field-type behavior (the "Not supported" rule)

| `FieldType` | Shown in panel | Behavior selector | Prints |
|---|---|---|---|
| **Text** (0) | Yes | Hide / Security Code / Static Text | Yes |
| **Barcode** (7) | Yes | Hide / Security Code / Static Text *(= barcode content)* | Code128 + QR |
| **Image** (5) — e.g. church logo | Yes | **"Not supported" (disabled)** | **Yes** — prints as designed |
| **Icon** (4) — Font Awesome glyph | Yes | **"Not supported" (disabled)** | See §7.2 |
| **AttendeePhoto** (6) | Yes | **"Not supported" (disabled)** | No (per-attendee; not applicable to blanks) |
| **Line / Rectangle / Ellipse** (1/2/3) | No (decoration) | — | Yes, rendered automatically |

**"Not supported" semantics.** For Image, Icon, and AttendeePhoto fields the
behavior selector reads **"Not supported"** and is **disabled**: the field's content
is not operator-configurable (there is no Hide/Code/Text choice for a graphic). This
does **not** mean the field is dropped — an Image (logo) still prints as designed
(§7.3). It means only that the operator cannot substitute a value into it.

### 6.3 Field classification & security-code detection
`sourceKey` (in a field's `ConfigurationValues`) is an opaque, multi-scheme string.
It is treated opaquely; the operator can always override per field. The schemes:

- **GUID** → a registered data source. The **security code** sources are
  `42961db8-eee8-401c-b8df-f13a20cac31b` (person),
  `c62d2d38-4c0e-490d-81d9-4b2ac88d25ad` (family), and
  `b66a29e1-d84c-4c4e-9c39-e22cf4cc9b9c` (attendance). Fields using these default to
  **Security Code**.
- **`person.<prop>`** → a person-property source (e.g. `person.nickname`,
  `person.lastname`).
- **`attribute:person:<guid>`** → a person-attribute value.
- **empty** → a **static-text** field (value in `staticText`) or a dynamic Lava
  field (`isDynamicText = true`, template in `dynamicTextTemplate`). Dynamic Lava
  fields cannot resolve without an attendee and default to Hide or Static Text.

For **ZPL-format** labels, field tokens are detected from `^FD…^FS`: `^FDWWW^FS` ⇒
security code, longer tokens ⇒ static text, short tokens ⇒ hidden, by default.

### 6.4 Conditional visibility
A field may carry a `ConditionalVisibility` rule that Rock evaluates against attendee
data. A blank label has no attendee, so these rules cannot be evaluated. **Policy:**
conditional fields are **hidden by default**, with an operator override to force-show
them (with a chosen value). This suppresses attendee-driven icons and optional notes
that would otherwise have no basis to appear on a blank.

### 6.5 Field value sourcing
Rock resolves a field's value from attendee data (data sources → formatters → Lava).
This application does **not** resolve attendee data at all: field values come solely
from operator configuration (empty / generated code / static text). The attendee
data layer is out of scope, which is what makes blank batch printing — with per-set
codes Rock's own pipeline never produces — possible.

---

## 7. JSON → ZPL rendering

The renderer walks a label's fields and emits ZPL for each, substituting the
operator-supplied value (§6.5) wherever Rock would have substituted attendee data.
The emission contract below is defined by Rock's `ZplLabelRenderer`.

### 7.1 ZPL emitted per field type

- **Label open/close:** `^XA^CI28^PW{wDots}^LL{hDots}` … `^XZ`. `^CI28` selects
  UTF-8. Dots = inches × DPI.
- **Text:** `^FO{l},{t}` followed by
  `^FB{w},{lines},0,{L|C|R}^A0{N|R|I|B},{hFont},{font}^FD{text}^FS`. Supports
  adaptive font sizing (`length=size;…`, e.g. `10=32;14=24`), rotation
  (0/90/180/270 → `N`/`R`/`I`/`B`), bold/condensed font-width adjustment,
  color inversion (`^FR`), max-length truncation, and collection formats
  (first-only / comma-delimited / one-per-line / two-column; ZPL line break `\&`).
  Font size in dots = `points / 72 × DPI`.
- **Line:** `^GB` (axis-aligned) or `^GD` (diagonal), with thickness and black/white.
- **Rectangle:** `^GB{w},{h},{thickness|fill},{B|W}[,{cornerRadius}]`.
- **Ellipse:** `^GE{w},{h},{thickness|fill},{B|W}`.
- **Barcode, Code128:** `^BY3^BCN,{hDots},N^FD{content}^FS`.
- **Barcode, QR:** encode content to a module matrix, pack to a GRF bitmap, emit
  `^GFA,{len},{len},{rowBytes},{data}`.
- **Image / Icon / AttendeePhoto:** rasterize to a 1-bit GRF bitmap and emit
  `^GFA,…` (§7.3).

### 7.2 Rendering support & dependencies

| Field support | Rendering | Dependency |
|---|---|---|
| Text, Line, Rectangle, Ellipse, Code128 barcode | native ZPL geometry/text | none |
| QR barcode | matrix → GRF → `^GFA`, with a Deflate+base64 ZPL graphic compressor (`Zebra64`) | QRCoder (MIT) |
| Static image / logo | decode → resize → grayscale → threshold/dither → GRF → `^GFA` | WPF imaging (WIC, in-box) |
| Font Awesome icons | glyph rendering → GRF → `^GFA` | an imaging/font toolkit + the icon font |
| Attendee photo | not applicable to blank labels (no attendee) | — |

Icons on the shipped system labels are all attendee-conditional (§6.4), so they do
not appear on blanks regardless of whether icon rendering is implemented.

### 7.3 Images and logos
A church logo is an **Image** field. Its image bytes are stored **inline** in the
label as base64 (`ConfigurationValues["imageData"]`) — a standard image file
(PNG/JPEG), fetched with the label definition, with no separate asset request.

ZPL cannot embed a PNG/JPEG directly; the `^GF`/`^GFA` graphic command requires
**GRF**, a 1-bit-per-dot monochrome bitmap with byte-padded rows. The image is
therefore: base64-decoded → decoded to pixels → resized to fit and centered →
grayscaled → optionally dithered → thresholded at 50% → bit-packed to GRF →
compressed (`Zebra64`) → emitted as `^GFA,…`. The decode/resize/grayscale stage uses
in-box WPF imaging (WIC).

A 1-bit thermal render of a gradient or color logo looks coarse; a clean
black-and-white logo prints crisply. A Bayer-8×8 ordered dither improves detailed
logos.

---

## 8. Security-code generation

- **Random:** alphanumeric (digits + uppercase letters), configurable length.
- **Sequential:** integer, zero-padded to the configured length; the last value is
  persisted so successive runs continue from where they left off.
- **Prefix:** a short string (default `M`) prepended to every code.
- **One code per set** of labels; every label in a set shares that set's code.

---

## 9. Batch printing

```
for each set 1..N:
    code = generateCode()                     # random or sequential, + prefix
    for each selected label:
        values = behaviorConfig.resolve(label, code)   # Hide / Code / StaticText
        zpl    = render(label, values)                 # §7
        send(zpl)                                       # TCP:9100 or share
```

- **Printer targets:** network (`IP:9100` raw TCP) or a Windows shared/raw printer.
- End-of-label control (cut / suppress-backfeed) is appended as appropriate; Rock's
  `LabelPrintProvider` documents the control codes.

---

## 10. Preview

Rendered ZPL is previewed via the **Labelary** API (`POST` ZPL, receive a PNG).
Two modes are offered: preview a label with all fields shown, and preview it as
configured (with a sample code substituted).

---

## 11. Persistence / settings

A settings file stores: server address, username, code type / prefix / length /
sequential start, printer type and address, copies, and the preview mode. The
current label set may be auto-saved so the operator resumes where they left off.

---

## 12. Assumptions to confirm

The following are assumed by this design and should be validated against the target
environment before and during implementation.

1. **Authentication (v17+).** That `POST /api/Auth/Login` (cookie) and/or a REST API
   key (`Authorization-Token`) are available and sufficient to read
   `/api/CheckInLabels` on the target server, and which the application should use.
2. **Printer DPI.** Labels are authored in inches; dot conversion requires the target
   printer's DPI (commonly 203 or 300). Assumes DPI can be configured per printer.
3. **Printer connectivity.** That printers are reachable as raw TCP `:9100` or as a
   Windows shared/raw printer at the deployment.
4. **Printer ZPL capability.** That target printers accept `^CI28` (UTF-8), the
   scalable font `^A0`, and `^GFA` graphics (needed for logos and QR). True for
   modern Zebra ZPL II printers; confirm for older or third-party units.
5. **Rendering fidelity.** That reproducing the renderer's geometry and font math
   yields output matching Rock. The rendered output must be validated against
   Labelary and/or a Rock-printed reference, especially adaptive font sizing,
   `^FB` line counting, and rotation offsets.
6. **Barcode content (product decision).** That operators want a Barcode field's
   content set to the generated security code when "Security Code" is selected.
7. **Conditional-field default (product decision).** That hiding conditional fields
   on blanks by default (operator-overridable) is the desired behavior.
8. **Schema stability v17→v21.** That the `DesignedLabelBag` / `ConfigurationValues`
   schema and the `/api/CheckInLabels` route are stable across the target versions.
   A schema version should be pinned and tested per target.
9. **ZPL-format and custom labels.** The raw-ZPL path (token detection) and custom,
   designer-built labels (vs. the built-in system labels) should be validated against
   a real church's label set. In particular, confirm `sourceKey` schemes and that
   empty-`sourceKey` reliably identifies operator-editable static fields.
10. **Self-contained definitions.** That everything required to render is present in
    `Content` (geometry + `ConfigurationValues`, including inline image base64), with
    no separate asset fetch — confirm for labels that use images or attributes.

---

## 13. Non-goals

- Using Rock to render or print (Rock renders only inside a live check-in).
- Live check-in / attendance integration.
- Attendee photos (per-person; not applicable to blank labels).
- Cross-platform support (Windows only).

---

## 14. Delivery phases & licensing

Functionality is delivered in phases so a usable tool ships early:

1. **Core:** Rock auth, label list and fetch, `DesignedLabelBag` parsing, the field
   inventory and behavior UX, the renderer for text + shapes + Code128, the
   security-code generator, the batch engine, printing, and Labelary preview.
2. **QR barcodes.**
3. **Logos** (static-image rendering).
4. **Icons** (Font Awesome glyph rendering) — optional; see §7.2.

**Licensing:**
- Rendering logic reproduced from Rock is subject to the **Rock Community License**.
- **QRCoder** — MIT.
- **WPF imaging (WIC)** — in-box with .NET on Windows; no added dependency.
- A third-party imaging/font toolkit (only if icon rendering is implemented) may
  carry its own license terms to evaluate.
