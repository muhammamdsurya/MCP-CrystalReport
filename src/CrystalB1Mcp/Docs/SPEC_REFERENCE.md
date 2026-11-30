# Crystal B1 MCP: Spec Reference

Reference for `create_report` specs and `modify_report` operations. Works for SAP Business One and any other database.

## Two ways to build a report
| | **A. Layout (recommended)** | **B. Low-level spec** |
|---|---|---|
| Template | Already holds the database (connection, tables, links made in Crystal **Database Expert**: SQL Server, HANA, ODBC, Command) | Any template (blank or company letterhead) |
| Spec | `layout` with columns, groups, totals | `datasource`, `tables`, `sections` with objects in twips |
| Positions | Computed by the server | Written by you |

Rules:
- No `datasource` / `tables` / `commands` in the spec → the template is assumed to contain the database.
- `datasource.type` only supports `odbc_dsn`. For SQL Server/HANA/B1, set the connection in the template with Database Expert.
- Run `inspect_report` on the template first: its `tables[].fields[].ref` (e.g. `{T.LineTotal}`) are the field references to use.

## Units & coordinates
- All positions/sizes are **twips**: 1440 = 1 inch, **567 = 1 cm**, 20 = 1 pt.
- `left`/`top` are relative to the section's top-left corner.
- A4 landscape content width with 1 cm margins ≈ 15700; A4 portrait ≈ 10770.
- Row height: 8 pt ≈ 224, 10 pt ≈ 280.

## Field references
| Syntax | Meaning | Example |
|---|---|---|
| `Alias.Field` (braces optional) | database field | `T.LineTotal`, `{T.LineTotal}` |
| `@Name` | formula | `@NetAmount` |
| `?Name` | parameter | `?DocNum` |

Inside **formula text** use normal Crystal syntax: `{T.LineTotal}`, `{@Other}`, `{?Param}`.
Keep table aliases short, without `#` or `.`.

## Section names (canonical)
`ReportHeader`, `PageHeader`, `GroupHeader1..N`, `Details`, `GroupFooter1..N`, `PageFooter`, `ReportFooter`.
- `GroupHeader1` / `GroupFooter1` = outermost group.
- Group sections exist only after their group is added (create_report handles the order).
- Extra sections in one area: `PageHeader:2`, `Details:2`, … Create them with `newSections` (create_report) or `add_section` (modify_report); new sections are appended at the end of the area by default.
- `inspect_report` returns the same canonical names.

## A. Layout spec
```json
{
  "template": "Penjualan_Data.rpt",
  "output": "Laporan_Penjualan.rpt",
  "overwrite": true,
  "sorts": [ { "field": "T.DocDate", "direction": "asc" } ],
  "layout": {
    "title": "LAPORAN PENJUALAN",
    "subtitle": "Per customer",
    "font": { "name": "Arial", "size": 8 },
    "groups": [ { "field": "T.CardName", "label": "Customer", "show": ["T.CardCode"] } ],
    "columns": [
      { "field": "T.DocNum",    "label": "No. Dok", "width": 1,   "decimals": 0 },
      { "field": "T.DocDate",   "label": "Tanggal", "width": 1.2, "align": "center" },
      { "field": "T.ItemCode",  "label": "Item",    "width": 2 },
      { "field": "T.Quantity",  "label": "Qty",     "width": 1,   "decimals": 2, "thousands": true },
      { "field": "T.LineTotal", "label": "Total",   "width": 1.5, "decimals": 2, "thousands": true, "total": "sum" }
    ]
  }
}
```

| `layout` key | Default | Notes |
|---|---|---|
| `title`, `subtitle` | - | Printed centered at the top of PageHeader. `title` also becomes Summary Info title. |
| `font` | spec `defaultFont`, else Arial 8 | `{name, size}`. Row height follows the size. |
| `width` | page spec → template content width → A4 landscape, 1 cm margins | Content width in twips. |
| `columns[]` | required, ≥ 1 | `field` (required), `label` (default: field name), `width` (relative weight, default 1), `align` (default: right for numbers, left otherwise), `decimals`, `thousands`, `total`: `sum` \| `count` \| `avg` \| `min` \| `max`. |
| `groups[]` | - | `field` (required), `label`, `show` (extra fields printed in the group header), `decimals`, `thousands`. |
| `grandTotal` | `true` | Grand total row in ReportFooter for columns with `total`. |
| `grandTotalLabel` | `Grand Total` | |
| `printDate` | `true` | PageFooter left: `Dicetak: dd-MMM-yyyy`. |
| `pageNumber` | `true` | PageFooter right: `Halaman x dari y`. |

What the server generates:
- **PageHeader**: title, subtitle, line, column headers, line. Placed **below** any objects already in the template section (logo, company name).
- **GroupHeaderN**: label + group value (+ `show` fields). **GroupFooterN**: `Total <label>` with one aggregate per `total` column (suppressed when no column has a total).
- **Details**: one row per record. **ReportFooter**: grand total. **PageFooter**: print date and page number.
- ReportHeader is suppressed unless the template already has objects there.

Combining with other spec keys:
- `formulas`, `sorts`, `parameters`, `recordSelection`, `page` work together with `layout`. Use a formula for computed columns (`"field": "@NetAmount"`); give it `"type": "number"` so it is right-aligned.
- Use `layout.groups` **or** `spec.groups`, not both.
- `spec.sections` is applied after the layout: add objects or override `height` / `suppress`.
- Groups on database fields are numbered before groups on formulas.

## B. Low-level spec
```json
{
  "output": "Laporan_Penjualan.rpt",
  "template": "Template_Logo.rpt",
  "overwrite": true,
  "title": "Laporan Penjualan",
  "continueOnError": false,
  "datasource": { "type": "odbc_dsn", "dsn": "MY_DSN", "user": "", "password": "" },
  "tables":   [ { "name": "Sales.csv", "alias": "T" } ],
  "commands": [ { "alias": "CMD", "sql": "SELECT ... FROM ..." } ],
  "links":    [ { "from": "T.CardCode", "to": "C.CardCode", "join": "inner|left|right" } ],
  "parameters": [ { "name": "CardCode", "type": "string", "prompt": "Customer (kosong = semua)", "multi": false } ],
  "groups":   [ { "field": "T.CardName" } ],
  "formulas": [ { "name": "TotalCustomer", "text": "Sum({T.LineTotal}, {T.CardName})", "syntax": "crystal" } ],
  "sorts":    [ { "field": "T.DocDate", "direction": "asc" } ],
  "recordSelection": "{?CardCode} = \"\" or {T.CardCode} = {?CardCode}",
  "page": { "orientation": "landscape", "paper": "A4", "margins": { "left": 567, "top": 567, "right": 567, "bottom": 567 } },
  "defaultFont": { "name": "Arial", "size": 8 },
  "newSections": [ { "area": "Details", "height": 240, "conditional": { "suppress": "IsNull({T.Remarks})" } } ],
  "sections": {
    "ReportHeader": { "suppress": true },
    "PageHeader:2": { "height": 1000, "objects": [ /* objects */ ] },
    "GroupHeader1": { "height": 300, "backgroundColor": "#EEF3FA", "keepTogether": true, "objects": [ /* objects */ ] },
    "Details": { "height": 240, "objects": [ /* objects */ ] },
    "Details:2": { "objects": [ /* objects */ ] },
    "ReportFooter": { "height": 4400, "objects": [ /* chart / subreport objects */ ] }
  }
}
```
- Relative `output` → output folder; relative `template` → template folder (default: `CRMCP_DEFAULT_TEMPLATE`).
- Table names must match the ODBC driver exactly; check with `describe_dsn`. CSV files: Jet text driver → `Name.csv`, ACE text driver → `Name#csv`.
- Parameter types: `string | number | currency | date | datetime | boolean`.
- Execution order (automatic): datasource → tables/commands → links → parameters → groups on DB fields → formulas → groups on formulas → sorts → record selection → page → title → newSections → sections & objects (in the order written). `Sum(x, {group field})` formulas work because groups come first.
- Company letterhead templates: put the logo in `PageHeader` and leave an empty `PageHeader:2` for report content, so content never overlaps the logo.

## Objects (inside `sections.<Name>.objects[]` or `add_object.object`)
```json
{ "type": "field", "field": "T.LineTotal", "name": "fTotal",
  "left": 12000, "top": 0, "width": 1500, "height": 220,
  "font": { "name": "Arial", "size": 8, "bold": false, "italic": false, "color": "#000000" },
  "align": "left|center|right|justify", "canGrow": false, "suppress": false, "suppressIfDuplicated": false,
  "decimals": 2, "thousands": true, "decimalSymbol": ",", "thousandSymbol": ".",
  "negative": "minus|bracket|trailing|none", "currencySymbol": "Rp ", "currencyPosition": "leading|trailing",
  "suppressIfZero": false, "zeroAs": "0,00",
  "dateFormat": "dd-MMM-yyyy HH:mm",
  "background": "#FFF2CC", "border": true, "borderColor": "#000000",
  "conditional": { "color": "if CurrentFieldValue < 0 then crRed else crBlack", "bold": "CurrentFieldValue < 0" } }

{ "type": "text", "text": "Line 1\nLine 2", "left": 0, "top": 0, "width": 6000, "height": 300,
  "font": { "size": 12, "bold": true }, "align": "center" }

{ "type": "line", "left": 0, "top": 960, "width": 15700, "thickness": 10, "color": "#000000" }
{ "type": "box",  "left": 0, "top": 0, "width": 15700, "height": 600 }
```
- `name` is optional (auto: fld1, txt2, …). Name objects you will change later.
- `font` is merged over `defaultFont` (e.g. `{ "bold": true }` keeps the default size).
- `decimalSymbol` / `thousandSymbol` default to the Windows regional settings. Zero is shown (`zeroAs`, default `0` + decimals) unless `suppressIfZero` is true.
- `dateFormat` uses .NET-style patterns on date, datetime and time fields: `d dd M MM MMM MMMM yy yyyy H HH h hh m mm s ss tt`, other characters are separators, `'text'` is literal. Day names (`ddd`, `dddd`) are not supported; use a formula for those.
- Format errors fail the operation (nothing is saved), so a saved report always has the requested format.
- A section is raised automatically when it is lower than its objects' bottom edge.
- Column headers are plain `text` objects.

## Conditional formatting
`conditional` on an object (`add_object`, `format_object`). Values are Crystal formulas; `CurrentFieldValue` refers to the field itself.

| Key | Formula returns | Example |
|---|---|---|
| `suppress` | boolean | `{T.Qty} = 0` |
| `color` | color | `if CurrentFieldValue < 0 then crRed else crBlack` |
| `bold`, `italic` | boolean | `CurrentFieldValue < 0` |
| `background` | color | `if {T.LineTotal} > 1000000 then crYellow else crNoColor` |
| `align` | alignment | `if {T.Type} = "H" then crCenteredAlign else crDefaultAlign` |
| `displayString` | string | `ToText(CurrentFieldValue, 0) & " pcs"` |

Colors: `crBlack crRed crGreen crBlue crYellow crSilver crGray crWhite crNoColor` or `Color(r, g, b)`.

## Section options
For `set_section` and for `sections.<Name>` / `newSections[]` in create_report.

| Key | Type | Meaning |
|---|---|---|
| `height` | twips | Section height |
| `suppress` | bool | Hide the section |
| `newPageBefore`, `newPageAfter` | bool | Page break |
| `keepTogether`, `suppressIfBlank`, `printAtBottom`, `resetPageNumberAfter`, `underlay` | bool | Crystal section options |
| `backgroundColor` | `#RRGGBB` | Background |
| `conditional` | object | Formulas for `suppress`, `newPageBefore`, `newPageAfter`, `keepTogether`, `background` |

Example (zebra rows): `{ "op": "set_section", "section": "Details", "conditional": { "background": "if RecordNumber mod 2 = 0 then Color(242,242,242) else crNoColor" } }`.

## Charts
`add_chart` (modify_report) or an object `{ "type": "chart", "chartType": "bar", ... }` in create_report sections.
```json
{ "type": "chart", "chartType": "bar|line|area|pie|doughnut", "name": "chSales",
  "by": "T.CardName", "value": "T.LineTotal", "summary": "sum|count|avg|max|min|distinctcount",
  "title": "Penjualan per customer", "subtitle": "",
  "left": 0, "top": 200, "width": 7000, "height": 4000 }
```
- `by` must be a group field. In `ReportHeader` / `ReportFooter` use the outermost group (group 1). In `GroupHeaderN` / `GroupFooterN` use group N+1 (a chart per group N, broken down by group N+1).
- The summary field is created automatically. Crystal also places a summary object in the group footer; the server hides it and keeps the section height.

## Subreports and cross-tabs
`add_subreport` (modify_report) or an object `{ "type": "subreport", ... }` in create_report sections.
```json
{ "type": "subreport", "name": "Rekap", "path": "Rekap_Sub.rpt",
  "left": 0, "top": 60, "width": 9000, "height": 500,
  "links": [ { "main": "T.DocEntry", "sub": "D.DocEntry" } ] }
```
- `path` is an existing `.rpt` (relative: output folder, then templates folder). Build it first with `create_report`.
- `links` filters the subreport per main record (`main` = main report field, `sub` = subreport field; optional `parameter`).
- Cross-tabs cannot be defined through the Crystal runtime API. Design the cross-tab in Crystal Designer as its own `.rpt`, then insert it with `add_subreport`.

## modify_report operations
Tool arguments: `source`, `output?` (empty = overwrite `source`, with a `.bak` copy), `overwrite?` (required to replace an existing `output` other than `source`), `backup?`, `continueOnError?`.

Each item of `operations` is `{ "op": "<name>", ...args }`.
| op | args |
|---|---|
| set_datasource_dsn | dsn, user?, password?; replaces every main-report connection (subreports untouched) |
| add_table | name, alias?, qualifiedName? |
| add_command | alias, sql |
| add_link | from, to, join? |
| add_parameter | name, type, prompt?, multi? |
| add_formula | name, text, syntax? (crystal/basic), type? |
| set_formula | name, text |
| remove_formula | name |
| set_record_selection | text ("" clears it) |
| add_group | field |
| add_sort | field, direction? (asc/desc) |
| set_page | orientation? (portrait/landscape), paper? (A4/Letter/Legal/Folio; other values are rejected), margins? |
| set_title | title |
| set_section | section + any key from Section options |
| add_section | area (e.g. `Details`, `GroupFooter1`), index? (1-based, default end), height?, suppress?, conditional? |
| add_object | section, object |
| format_object | name + any format key of an object (font, align, decimals, dateFormat, negative, currencySymbol, background, border, conditional, ...) |
| remove_object | name |
| move_object | name, left?, top?, width?, height? |
| set_text | name, text |
| add_chart | section, by, value, type?, summary?, title?, subtitle?, name?, left, top, width, height |
| add_subreport | section, name, path, left, top, width, height, links? |

## Recommended workflow
1. `server_info`: check the template folder and process bitness.
2. `inspect_report` on the template to get field refs (layout flow), or `describe_dsn` to get table/column names (low-level flow).
3. `create_report`: read the operation log; fix failing operations and re-run (nothing is saved on error by default).
4. `inspect_report`: confirm sections, objects, formulas.
5. `export_report` (pdf): read `textPreview` to check values and alignment; adjust with `modify_report`.

## Notes
- To move a report to another database later, use Database → Set Datasource Location in Crystal Designer, or `set_datasource_dsn`; keep column names identical so the layout keeps working.
- `export_report` `logon` changes server, user and password only (not the database name).
- Backups: only `modify_report` overwriting its own `source` makes a `.bak`. `create_report` with `overwrite: true` and `export_report` replace the old file without a backup.
- Passwords in operation arguments are shown as `***` in the operation log.
- Do not put passwords or real client data in text objects, formulas or chat; use dummy data while designing.
