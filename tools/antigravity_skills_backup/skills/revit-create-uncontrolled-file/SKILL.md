---
name: revit-create-uncontrolled-file
description: >-
  Automates converting a Revit model into an UNCONTROLLED file with an interactive WPF UI allowing users to select
  which views/sheets to keep (pre-checking Starting View 'XX. HPCE_PAGE', logo 'HPCE.JPG', '{3D}', and 'STRUCT_*' 3D views),
  while deleting unselected views, purging Revit Links, CAD Imports/Links, unneeded Images/PDFs, Point Clouds,
  AND executing multi-pass Purge Unused.
---

# Revit Create UNCONTROLLED File Skill

## Overview
This skill provides automated Python procedures and an interactive WPF UI for converting a Revit model into a complete, clean **UNCONTROLLED** file (typically exported for external consultants or clients). 
It cleans up the model by:
1. Presenting an interactive WPF dialog that groups views/sheets, allows real-time search, quick selection, and pre-checks default core views.
2. Stripping away all unselected drawing elements (Sheets, Plan Views, Section Views, Elevation Views, Schedules, Legends, Drafting Views, Detail Views, and non-essential 3D views).
3. Purging all external links and imports (Revit Links, CAD DWG/DXF/DGN/SAT links & imports, non-essential Raster Images, PDFs, and Point Clouds).
4. Executing a **Multi-Pass Purge Unused** (`doc.GetUnusedElements()`) to remove all unused family types, symbols, materials, line styles, view templates, and object styles until no unused elements remain.

It defaults to preserving:
- The **Starting View**: `XX. HPCE_PAGE` (or active starting view).
- The **Starting View Logo**: `HPCE.JPG` image type.
- The **Active / Default 3D Views**: `{3D}`, `{3D - HAI}`.
- The **Publish 3D Views**: All 3D views starting with `STRUCT_` (e.g. `STRUCT_BASEMENT 1..4`, `STRUCT_COORDINATION`, `STRUCT_GROUNDFLOOR`).
- Any additional views/sheets chosen by the user in the WPF UI dialog.

## Prerequisites & Connection
- Active Revit application (e.g. Revit 2024, 2025, or 2026) running with `pyRevit` and `revit_mcp` routes server active on `http://127.0.0.1:<port>/revit_mcp/execute_code/` (e.g., port 48884, 48885, or 48886).

## Deletion Criteria & Protected Elements

### 🛡️ Protected Views & Assets (MUST KEEP)
- **Starting View**: `XX. HPCE_PAGE` (DraftingView or configured starting view).
- **Starting View Logo Image**: `HPCE.JPG` (ImageType).
- **Default/Working 3D Views**: `{3D}`, `{3D - HAI}`, or active open 3D view in `uidoc.GetOpenUIViews()`.
- **Publish 3D Views**: 3D views starting with `STRUCT_` (e.g., `STRUCT_BASEMENT 1`, `STRUCT_BASEMENT 2`, `STRUCT_BASEMENT 3`, `STRUCT_BASEMENT 4`, `STRUCT_COORDINATION`, `STRUCT_GROUNDFLOOR`).
- **Internal System Views**: `ProjectBrowser`, `SystemBrowser`, `v.IsTemplate == True`.

### 🗑️ Deleted View Types
- `ViewType.DrawingSheet` (All Sheets / Drawing Sheets)
- `ViewType.FloorPlan`, `ViewType.CeilingPlan`, `ViewType.EngineeringPlan`, `ViewType.AreaPlan` (All Plan Views)
- `ViewType.Section` (All Section Views)
- `ViewType.Elevation` (All Elevation Views)
- `ViewType.ThreeD` (All 3D views except protected 3D views)
- `ViewType.DraftingView` (All drafting views except Starting View)
- `ViewType.Legend` (All Legend views)
- `ViewType.Schedule`, `ViewType.ColumnSchedule`, `ViewType.PanelSchedule`, `ViewType.CostReport`, `ViewType.LoadsReport` (All Schedule views)
- `ViewType.Detail` (All Detail views)

### 🗑️ Deleted Links & Imports
- `RevitLinkInstance` & `RevitLinkType` (All linked Revit models)
- `ImportInstance` (All linked/imported CAD files: DWG, DXF, DGN, SAT, SKP)
- `ImageType` (All raster images & imported PDF files EXCEPT `HPCE.JPG`)
- `PointCloudInstance` & `PointCloudType` (All point cloud scans)

---

## Complete Automation Code Pattern

```python
import traceback
from pyrevit import revit, DB
from System.Collections.Generic import List, HashSet

doc = revit.doc
uidoc = revit.uidoc

# --- STEP 1: COLLECT VIEWS, SHEETS, LINKS & IMPORTS ---
open_view_ids = [uv.ViewId for uv in uidoc.GetOpenUIViews()]
starting_v_settings = DB.StartingViewSettings.GetStartingViewSettings(doc)
starting_v_id = starting_v_settings.ViewId if starting_v_settings else DB.ElementId.InvalidElementId

ids_to_delete = List[DB.ElementId]()
protected_views = []

# A. Collect Views & Sheets to delete
for v in DB.FilteredElementCollector(doc).OfClass(DB.View):
    if v.IsTemplate:
        continue
    
    v_id = v.Id
    v_name = v.Name
    v_type = v.ViewType
    
    is_open_3d = (v_id in open_view_ids and v_type == DB.ViewType.ThreeD)
    is_starting = (v_id == starting_v_id or v_name == "XX. HPCE_PAGE")
    is_protected_3d = (v_type == DB.ViewType.ThreeD and (v_name in ["{3D}", "{3D - HAI}"] or v_name.startswith("STRUCT_")))
    
    if is_open_3d or is_starting or is_protected_3d:
        protected_views.append((v_name, str(v_type)))
        continue
        
    if v_type in [
        DB.ViewType.DrawingSheet, DB.ViewType.FloorPlan, DB.ViewType.CeilingPlan,
        DB.ViewType.EngineeringPlan, DB.ViewType.AreaPlan, DB.ViewType.Section,
        DB.ViewType.Elevation, DB.ViewType.ThreeD, DB.ViewType.DraftingView,
        DB.ViewType.Legend, DB.ViewType.Schedule, DB.ViewType.ColumnSchedule,
        DB.ViewType.PanelSchedule, DB.ViewType.CostReport, DB.ViewType.LoadsReport,
        DB.ViewType.Detail
    ]:
        ids_to_delete.Add(v_id)

# B. Collect Links & Imports to delete (Keep HPCE.JPG)
for inst in DB.FilteredElementCollector(doc).OfClass(DB.RevitLinkInstance):
    ids_to_delete.Add(inst.Id)
for lt in DB.FilteredElementCollector(doc).OfClass(DB.RevitLinkType):
    ids_to_delete.Add(lt.Id)
for imp in DB.FilteredElementCollector(doc).OfClass(DB.ImportInstance):
    ids_to_delete.Add(imp.Id)

for img in DB.FilteredElementCollector(doc).OfClass(DB.ImageType):
    param = img.get_Parameter(DB.BuiltInParameter.SYMBOL_NAME_PARAM)
    img_name = param.AsString() if param else str(img.Id)
    if "HPCE.JPG" not in img_name.upper():
        ids_to_delete.Add(img.Id)

try:
    for pc in DB.FilteredElementCollector(doc).OfClass(DB.PointCloudInstance):
        ids_to_delete.Add(pc.Id)
except:
    pass

# --- STEP 2: DELETE VIEWS, SHEETS, LINKS & IMPORTS ---
if ids_to_delete.Count > 0:
    with revit.Transaction("Create Uncontrolled Model - Clean Views & Purge Links"):
        deleted = doc.Delete(ids_to_delete)
        print("Deleted {} view/sheet/link elements.".format(len(deleted)))

# --- STEP 3: MULTI-PASS PURGE UNUSED ---
if hasattr(doc, 'GetUnusedElements'):
    total_purged = 0
    pass_num = 1
    while True:
        unused_ids = doc.GetUnusedElements(HashSet[DB.ElementId]())
        if not unused_ids or len(unused_ids) == 0:
            break
            
        with revit.Transaction("Purge Unused Elements - Pass {}".format(pass_num)):
            deleted = doc.Delete(unused_ids)
            total_purged += len(deleted)
            
        pass_num += 1
        if pass_num > 10:
            break
    print("Purge Unused completed in {} passes ({} unused elements purged).".format(pass_num - 1, total_purged))
```

## Common Mistakes & Precautions
1. **Deleting HPCE.JPG**: Starting view `XX. HPCE_PAGE` relies on `HPCE.JPG`. Do NOT delete `HPCE.JPG` image type.
2. **Deleting STRUCT_* 3D views**: 3D Publish views (`STRUCT_BASEMENT 1..4`, `STRUCT_COORDINATION`, `STRUCT_GROUNDFLOOR`) must be protected when present.
3. **Single-Pass Purge**: Running purge unused once leaves nested unused elements behind. Always loop `doc.GetUnusedElements()` until 0 elements are returned.
4. **Missing System.Core Reference for HashSet**: In Revit 2024 (.NET Framework 4.8), importing `HashSet` from `System.Collections.Generic` throws `ImportError: Cannot import name HashSet` unless `clr.AddReference("System.Core")` is explicitly loaded first.
