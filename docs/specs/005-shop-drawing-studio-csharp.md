# Spec 005 — Shop Drawing Pro (3-Tab C# Native Studio)

- **Owner:** Hai To (HPCE Pty Ltd)
- **Solution:** `RevitAddins/HT.PrecastModel` (Multi-version Revit 2024 `net48` / Revit 2025–2026 `net8.0-windows`)
- **Ribbon Location:** Tab `HT Tool C#` → Panel `Precast Sheet` → PushButton **`Shop Drawing Pro`** (hot-reloadable via `Reload C#`)
- **Reference Template Sheet:** `L1P010` (`HPCE - Title block - SD - A3 : A3`, `PLAN`, `A`, `B`, `REO`, `Part List`, `Wall Schedule`, `DUMMY JOINT DETAIL`)

## 1. Goals & 3-Tab Separation
Provide **1 unified C# Native tool** with a shared Template Sheet selector + multi-select Assembly target list + Live A3 Blueprint Preview, and **3 distinct Tabs**:

1. **Tab 1 — `1. Layout & Sheet` (Package A):**
   - Create/sync Sheet with Template TitleBlock + copy all non-readonly Yes/No TitleBlock flags (`FOR CONSTRUCTION`, `15 MPa`, `COLOR`, `IFA`, `700mm`, etc.).
   - Synthesize Assembly Detail Views (`PLAN - <ASM>`, `A - <ASM>`, `B - <ASM>`, `REO - <ASM>`) in the target wall's 3D local orthonormal frame `(Wx, Wy, Wz)` with smart `AS CAST` face detection, rotated/angled wall support, `ViewFamilyType = SECTION SHOP`, exact `ViewTemplate`, `Scale`, `CropBox` (full-panel margin preservation vs local 1:10 detail crop anchoring), `CutPlane`/`Origin`, `FarClipOffset`, `Detail Number`, `Title on Sheet`, `ViewportType`, `BoxCenter`, and `LabelOffset`.
   - Create & place Assembly Schedules (`Part List` via `CreatePartList`, `Wall Schedule` via `CreateSingleCategorySchedule`), apply Schedule `ViewTemplate`, copy column widths, and place at exact `ScheduleSheetInstance.Point`.
   - Place Template Legends (`DUMMY JOINT DETAIL`, `CENTRE OF GRAVITY`, etc.) at exact `BoxCenter`.
   - Support 2 target-sheet modes: **Fill Missing Only** (keep existing views/sheet, add missing items & align positions) and **Rebuild Fresh** (delete old views/schedules/viewports and recreate cleanly from template).

2. **Tab 2 — `2. Sheet + Auto Dim` (Package B):**
   - Execute full Tab 1 pipeline, then invoke `AutoDimExecutionService` directly on the target `PLAN` view (Overall `4.0`, Diagonal, Spot `T.O.P`/`B.O.P`, Void/Grout Tubes, Top/Side Lifters, Cast-in Plates, Bracing, Wall Recess, Stepped Ferrule in/outside Recess, Vertical & Horizontal Red Dummy Joints).
   - Call `ResyncViewportPositions` after dimensioning so Viewport `BoxCenter` and `LabelOffset` never shift on the A3 Sheet.

3. **Tab 3 — `3. Full Clone 3.0` (Package C):**
   - Execute full Tab 1 pipeline, then run full C# 2D & Annotation Clone across paired views (`PLAN→PLAN`, `A→A`, `B→B`, `REO→REO`):
     - Copy 2D details preserving `DB.Group` (Lesson 17), rotate pasted elements on horizontal sections (`A`/`B`) to cancel Revit World-axis paste drift, translate connected clusters using 9-Zone Bounding Box Anchor, and place `G central panel` at exact 3D solid centroid.
     - Clone `IndependentTag`, `SpotDimension`, and `Dimension` (Horizontal, Vertical, Diagonal via 3D corner endpoints Lesson 24, Angular, filtering `:CUT_EDGE` junk, preserving multi-reference cast-in plates, and recreating `N@S=L` collapsed spacing overrides).
     - Call `ResyncViewportPositions` after cloning.

## 2. Acceptance Criteria
- Clean build (`0 Warning / 0 Error`) for Revit 2024 (`net48`), Revit 2025 (`net8.0-windows`), Revit 2026 (`net8.0-windows`).
- All pure C# unit tests pass (`CurvedWallMathTests`, `AutoDimLayoutEngineTests`, `ShopDrawingMathTests`).
- Live verification via Revit MCP `48886` on `TL5-CP010` using `L1P010` as Template Sheet across Tabs 1, 2, and 3 with exported A3 Sheet visual QA.
