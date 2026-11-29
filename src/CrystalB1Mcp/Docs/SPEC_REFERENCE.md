# Crystal B1 MCP — Spec Reference (v0.1)

## Units & coordinates
- All positions/sizes are **twips**: 1440 = 1 inch, **567 = 1 cm**, 20 = 1 pt.
- `left`/`top` are relative to the section's top-left corner.
- A4 landscape = 16838 x 11906 twips. With 1 cm margins, content width ≈ 15700.
- A4 portrait content width with 1 cm margins ≈ 10770.
- Row height for an 8 pt font ≈ 220–240; for 10 pt ≈ 280.

## Field references
| Syntax | Meaning | Example |
|---|---|---|
| `Alias.Field` (braces optional) | database field | `WF.CostPerUnit`, `{WF.CostPerUnit}` |
| `@Name` | formula | `@SumStep` |
| `?Name` | parameter | `?DeliveryNo` |

Inside **formula text** use normal Crystal syntax: `{WF.CostPerUnit}`, `{@Other}`, `{?Param}`.
The alias is whatever you set in `tables[].alias` (strongly recommended: short, no `#` or `.`).

## Section names (canonical)
`ReportHeader`, `PageHeader`, `GroupHeader1..N`, `Details`, `GroupFooter1..N`, `PageFooter`, `ReportFooter`.
- `GroupHeader1`/`GroupFooter1` = outermost group (the first `groups[]` entry).
- Group sections only exist after their group is added (create_report handles the order).
- Extra sections in one area: `Details:2`, `GroupHeader1:2` (v1 cannot create new sections; the template must already have them).
- inspect_report returns the same canonical names.

## create_report spec
```json
{
  "output": "My_Report.rpt",              // relative -> output folder
  "template": "Blank_A4_Landscape.rpt",   // relative -> template folder; default from server config
  "overwrite": true,
  "title": "Report title (Summary Info)",
  "continueOnError": false,
  "datasource": { "type": "odbc_dsn", "dsn": "DUMMY_HPP_CSV", "user": "", "password": "" },
  "tables":   [ { "name": "HPP_Waterfall_Dummy.csv", "alias": "WF" } ],
  "commands": [ { "alias": "CMD", "sql": "SELECT ... FROM ..." } ],
  "links":    [ { "from": "WF.DeliveryNo", "to": "RC.DeliveryNo", "join": "inner|left|right" } ],
  "parameters": [ { "name": "DeliveryNo", "type": "number", "prompt": "Delivery No (0 = semua)", "multi": false } ],
  "groups":   [ { "field": "WF.DeliveryNo" }, { "field": "WF.ItemCode" } ],
  "formulas": [ { "name": "SumStep", "text": "Sum({WF.StepChangePerUnit}, {WF.ItemCode})", "syntax": "crystal" } ],
  "sorts":    [ { "field": "WF.StageOrder", "direction": "asc" } ],
  "recordSelection": "{?DeliveryNo} = 0 or {WF.DeliveryNo} = {?DeliveryNo}",
  "page": { "orientation": "landscape", "paper": "A4", "margins": { "left": 567, "top": 567, "right": 567, "bottom": 567 } },
  "defaultFont": { "name": "Arial", "size": 8 },
  "sections": {
    "PageHeader": { "height": 1100, "objects": [ /* objects */ ] },
    "ReportHeader": { "suppress": true }
  }
}
```
Parameter types: `string | number | currency | date | datetime | boolean`.

Execution order (automatic): datasource → tables/commands → links → parameters → groups on DB fields → formulas
→ groups on formulas → sorts → record selection → page → title → sections & objects (in the order written).
A formula that uses `Sum(x, {group field})` works because groups are added before formulas.

## Objects (inside `sections.<Name>.objects[]` or `add_object.object`)
```json
{ "type": "field", "field": "WF.CostPerUnit", "name": "fCost",
  "left": 8850, "top": 0, "width": 1350, "height": 220,
  "font": { "name": "Arial", "size": 8, "bold": false, "italic": false, "color": "#000000" },
  "align": "left|center|right|justify", "decimals": 4, "thousands": true, "canGrow": false,
  "decimalSymbol": ",", "thousandSymbol": ".",   // default: regional Windows
  "suppressIfZero": false, "zeroAs": "0,0000",      // default: nol ditampilkan sesuai jumlah desimal
  "suppressIfDuplicated": false }

{ "type": "text", "text": "Line 1\nLine 2", "left": 0, "top": 0, "width": 6000, "height": 300,
  "font": { "size": 12, "bold": true }, "align": "center" }

{ "type": "line", "left": 0, "top": 1080, "width": 15700, "thickness": 10, "color": "#000000" }
{ "type": "box",  "left": 0, "top": 0, "width": 15700, "height": 600 }
```
- `name` is optional (auto: fld1, txt2, ...). Give names to objects you will change later.
- `font` falls back to spec `defaultFont`.
- Number/date formatting through `decimals`/`thousands` is best-effort; when the result log shows a format warning,
  use a formula such as `ToText({WF.CostPerUnit}, 4)` or `ToText({WF.ReferenceDate}, "dd-MMM-yyyy")`.
- Field labels/column headers are plain `text` objects (usually in PageHeader).

## modify_report operations
Each item is `{ "op": "<name>", ...args }`.
| op | args |
|---|---|
| set_datasource_dsn | dsn, user?, password? — replaces every main-report connection (subreports untouched in v1) |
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
| set_page | orientation?, paper? (A4/Letter/Legal/Folio), margins? |
| set_title | title |
| set_section | section, height?, suppress? |
| add_object | section, object |
| remove_object | name |
| move_object | name, left?, top?, width?, height? |
| set_text | name, text |

## Recommended workflow
1. `server_info` — check template exists and process bitness.
2. `describe_dsn` (no table) — get exact table names; `describe_dsn` with table — columns & sample rows.
3. `create_report` — read the operations log; fix failing operations and re-run (nothing is saved on error by default).
4. `inspect_report` — confirm sections/objects/formulas.
5. `export_report` (pdf) — read `textPreview` to check values and alignment; adjust with `modify_report`.

## SAP Business One notes
- v1 connects through an ODBC DSN (e.g. a CSV text DSN for mockups). To move to the B1 company database later,
  change the datasource in Crystal Designer (Database → Set Datasource Location) or with `set_datasource_dsn`
  pointing at a SQL Server/HANA DSN; keep column names identical so the layout keeps working.
- Do not put real client data (balances, passwords, personal data) into text objects or formulas.
