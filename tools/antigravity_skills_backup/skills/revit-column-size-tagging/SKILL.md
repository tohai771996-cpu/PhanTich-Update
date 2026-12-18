---
name: revit-column-size-tagging
description: >-
  Automates adding column size tags (HPCE_Column_Size Tag family) for columns and wall length tags
  (HPCE_Wall Length Tag family) for walls in Revit 2025. Places size/length tags directly below existing OVER tags
  at a fixed gap ΔY = 1.5 ft, preserving OVER tag positions, and automatically excluding LW and SW walls.
---

# Revit Column & Wall Size Tagging Skill

## Overview
This skill provides automated Python procedures for executing inside Revit 2025 via the `revit_mcp/execute_code/` HTTP API endpoint (or pyRevit / Revit API).
It identifies Columns and Walls tagged with `OVER` tags in the active view, excludes **LW** and **SW** walls, classifies columns as **rectangular** or **round**, and attaches/positions the corresponding `HPCE_Column_Size Tag` or `HPCE_Wall Length Tag` directly **below** the `OVER` tag at a **fixed vertical gap ($\Delta Y = 1.5\text{ ft}$)** while keeping the original `OVER` tag position unchanged.

## Prerequisites & API Connection
- **Revit 2025** running with `pyRevit` and `revit_mcp` routes server active on `http://127.0.0.1:48884/revit_mcp/execute_code/`.

## Tag Families & Symbols
- **Column Tag Family:** `HPCE_Column_Size Tag`
  - **Rectangular Column Symbol:** `RectangleColumn` (ID `17743401`)
  - **Round Column Symbol:** `RoundColumn` (ID `17743403`)
  - **Reference Over-Tag Symbol:** `COLUMN OVER` (Family: `HPCE_Column_Mark Tag`)
- **Wall Tag Family:** `HPCE_Wall Length Tag`
  - **Wall Length Symbol:** `WALL LENGTH` (ID `17739726`)
  - **Reference Over-Tag Symbols:** `WALL OVER`, `MARK(o)+CM` (Family: `HPCE_Wall+Cm_Mark Tag`)

## Exclusion Rules
- **Wall Exclusion:** Automatically **SKIP / IGNORE** any Wall whose Type name or Family name contains `LW` or `SW` (e.g. `250mm_LW1`, `SW1`, `SW2`, `Dincel Wall - 250mm_LW1`).

## Tag Placement Rules
1. **Unchanged Over-Tag Position:** The position of the existing `OVER` tag (`COLUMN OVER`, `WALL OVER`, `MARK(o)+CM`) is preserved exactly as set in Revit ($X_{\text{over}}, Y_{\text{over}}$).
2. **Vertical Alignment Directly Below:** Size/Length Tag is positioned directly **below** the `OVER` tag ($X_{\text{size}} = X_{\text{over}}$).
3. **Fixed Vertical Gap:** Vertical distance $\Delta Y = 1.50\text{ ft}$ ($Y_{\text{size}} = Y_{\text{over}} - 1.50\text{ ft}$).

## Python Automation Pattern

```python
import clr
from pyrevit import DB, revit

doc = revit.doc
active_view = doc.ActiveView

# 1. Get Tag Symbols
col_rect_sym = None
col_round_sym = None
wall_length_sym = None

collector = DB.FilteredElementCollector(doc).OfClass(clr.GetPythonType(DB.FamilySymbol))
for sym in collector:
    fam_name = sym.FamilyName if hasattr(sym, 'FamilyName') else ""
    sym_name = sym.get_Parameter(DB.BuiltInParameter.SYMBOL_NAME_PARAM).AsString() if sym.get_Parameter(DB.BuiltInParameter.SYMBOL_NAME_PARAM) else ""
    if fam_name == 'HPCE_Column_Size Tag':
        if sym_name == 'RectangleColumn': col_rect_sym = sym
        elif sym_name == 'RoundColumn': col_round_sym = sym
    elif fam_name == 'HPCE_Wall Length Tag' and sym_name == 'WALL LENGTH':
        wall_length_sym = sym

gap_distance = 1.50 # Fixed gap ΔY = 1.5 ft

# 2. Collect Column & Wall Hosts in active view
tag_collector = DB.FilteredElementCollector(doc, active_view.Id).OfClass(clr.GetPythonType(DB.IndependentTag))

col_hosts = {}
wall_hosts = {}

for tag in tag_collector:
    symbol = doc.GetElement(tag.GetTypeId())
    if not symbol: continue
    fam_name = symbol.FamilyName if hasattr(symbol, 'FamilyName') else ""
    sym_name = symbol.get_Parameter(DB.BuiltInParameter.SYMBOL_NAME_PARAM).AsString() if symbol.get_Parameter(DB.BuiltInParameter.SYMBOL_NAME_PARAM) else ""
    
    for tid in tag.GetTaggedElementIds():
        elem = doc.GetElement(tid.HostElementId)
        if not elem: continue
        eid = elem.Id.Value
        cat_name = elem.Category.Name if elem.Category else ""
        
        is_over = ("over" in sym_name.lower() or "o)+cm" in sym_name.lower())
        is_col_size = (fam_name == 'HPCE_Column_Size Tag')
        is_wall_length = (fam_name == 'HPCE_Wall Length Tag')
        
        if "column" in cat_name.lower() or "col" in cat_name.lower():
            if eid not in col_hosts: col_hosts[eid] = {'elem': elem, 'over_tag': None, 'size_tag': None}
            if is_over: col_hosts[eid]['over_tag'] = tag
            if is_col_size: col_hosts[eid]['size_tag'] = tag
        elif "wall" in cat_name.lower():
            if eid not in wall_hosts: wall_hosts[eid] = {'elem': elem, 'over_tag': None, 'length_tag': None}
            if is_over: wall_hosts[eid]['over_tag'] = tag
            if is_wall_length: wall_hosts[eid]['length_tag'] = tag

# 3. Process Columns
for col_id, data in col_hosts.items():
    col = data['elem']
    over_tag = data['over_tag']
    size_tag = data['size_tag']
    if not col or not over_tag: continue
    
    col_type = doc.GetElement(col.GetTypeId())
    fam_name = col_type.FamilyName if col_type else ""
    type_name = col_type.get_Parameter(DB.BuiltInParameter.SYMBOL_NAME_PARAM).AsString() if col_type and col_type.get_Parameter(DB.BuiltInParameter.SYMBOL_NAME_PARAM) else ""
    
    is_round = ("round" in fam_name.lower() or "round" in type_name.lower() or "tròn" in fam_name.lower() or "tròn" in type_name.lower())
    if not is_round and col_type:
        for p in col_type.Parameters:
            if "diameter" in p.Definition.Name.lower() or "bán kính" in p.Definition.Name.lower() or "đường kính" in p.Definition.Name.lower():
                is_round = True
                break
                
    target_sym = col_round_sym if is_round else col_rect_sym
    over_pos = over_tag.TagHeadPosition
    
    if not size_tag:
        ref = DB.Reference(col)
        new_head = DB.XYZ(over_pos.X, over_pos.Y - gap_distance, over_pos.Z)
        size_tag = DB.IndependentTag.Create(doc, active_view.Id, ref, False, DB.TagMode.TM_ADDBY_CATEGORY, DB.TagOrientation.Horizontal, new_head)
        size_tag.ChangeTypeId(target_sym.Id)
    else:
        size_tag.TagHeadPosition = DB.XYZ(over_pos.X, over_pos.Y - gap_distance, over_pos.Z)

# 4. Process Walls (Excluding LW and SW walls)
for wall_id, data in wall_hosts.items():
    wall = data['elem']
    over_tag = data['over_tag']
    length_tag = data['length_tag']
    if not wall or not over_tag: continue
    
    wtype = doc.GetElement(wall.GetTypeId())
    wtype_name = wtype.get_Parameter(DB.BuiltInParameter.SYMBOL_NAME_PARAM).AsString() if wtype and wtype.get_Parameter(DB.BuiltInParameter.SYMBOL_NAME_PARAM) else getattr(wtype, 'Name', '')
    wfam_name = wtype.FamilyName if hasattr(wtype, 'FamilyName') else ""
    
    full_wall_info = (wtype_name + " " + wfam_name).lower()
    
    # EXCLUSION RULE: Skip LW and SW walls
    if "lw" in full_wall_info or "sw" in full_wall_info:
        continue
        
    over_pos = over_tag.TagHeadPosition
    
    if not length_tag:
        ref = DB.Reference(wall)
        new_head = DB.XYZ(over_pos.X, over_pos.Y - gap_distance, over_pos.Z)
        length_tag = DB.IndependentTag.Create(doc, active_view.Id, ref, False, DB.TagMode.TM_ADDBY_CATEGORY, DB.TagOrientation.Horizontal, new_head)
        length_tag.ChangeTypeId(wall_length_sym.Id)
    else:
        length_tag.TagHeadPosition = DB.XYZ(over_pos.X, over_pos.Y - gap_distance, over_pos.Z)
```

## Validation & Verification
After execution, verify with:
```python
tag_collector = DB.FilteredElementCollector(doc, active_view.Id).OfClass(clr.GetPythonType(DB.IndependentTag))
col_size_tags = [t for t in tag_collector if doc.GetElement(t.GetTypeId()).FamilyName == 'HPCE_Column_Size Tag']
wall_len_tags = [t for t in tag_collector if doc.GetElement(t.GetTypeId()).FamilyName == 'HPCE_Wall Length Tag']
print("Total Column Size Tags in View:", len(col_size_tags))
print("Total Wall Length Tags in View:", len(wall_len_tags))
```
