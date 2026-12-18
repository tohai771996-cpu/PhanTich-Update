---
name: revit-check-missing-size-tags
description: >-
  Audits and checks structural columns and walls with OVER tags in Revit 2025 views to determine if they
  have corresponding size/length tags attached (HPCE_Column_Size Tag for columns, HPCE_Wall Length Tag for walls).
  Automatically excludes LW and SW walls, and returns detailed Element IDs for any untagged objects.
---

# Revit Check Missing Size Tags Skill

## Overview
This skill provides an automated inspection procedure in Revit 2025 to verify that all Columns and Walls tagged with `OVER` tags have their corresponding size or length tags attached.
- **Columns:** Verifies presence of `HPCE_Column_Size Tag` (`RectangleColumn` or `RoundColumn`) for columns tagged with `COLUMN OVER`.
- **Walls:** Verifies presence of `HPCE_Wall Length Tag` (`WALL LENGTH`) for walls tagged with `WALL OVER` or `MARK(o)+CM`.
- **Exclusion Rule:** Automatically skips **LW** and **SW** walls (containing `LW` or `SW` in wall type or family name).

## Prerequisites & API Connection
- **Revit 2025** running with `pyRevit` and `revit_mcp` server active on `http://127.0.0.1:48884/revit_mcp/execute_code/`.

## Python Inspection Script Pattern

```python
import clr
from pyrevit import DB, revit

doc = revit.doc
active_view = doc.ActiveView

print("Checking View:", active_view.Name, "| ID:", active_view.Id.Value)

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
            if eid not in col_hosts: col_hosts[eid] = {'elem': elem, 'over_tags': [], 'size_tags': []}
            if is_over: col_hosts[eid]['over_tags'].append((tag.Id.Value, sym_name))
            if is_col_size: col_hosts[eid]['size_tags'].append((tag.Id.Value, sym_name))
        elif "wall" in cat_name.lower():
            if eid not in wall_hosts: wall_hosts[eid] = {'elem': elem, 'over_tags': [], 'length_tags': []}
            if is_over: wall_hosts[eid]['over_tags'].append((tag.Id.Value, sym_name))
            if is_wall_length: wall_hosts[eid]['length_tags'].append((tag.Id.Value, sym_name))

# 1. Check Columns
cols_missing = []
for cid, data in col_hosts.items():
    if len(data['over_tags']) > 0 and len(data['size_tags']) == 0:
        elem = data['elem']
        etype = doc.GetElement(elem.GetTypeId())
        ename = etype.get_Parameter(DB.BuiltInParameter.SYMBOL_NAME_PARAM).AsString() if etype and etype.get_Parameter(DB.BuiltInParameter.SYMBOL_NAME_PARAM) else getattr(elem, 'Name', 'N/A')
        cols_missing.append((cid, ename, data['over_tags']))

# 2. Check Walls (Excluding LW and SW walls)
walls_missing = []
for wid, data in wall_hosts.items():
    if len(data['over_tags']) > 0 and len(data['length_tags']) == 0:
        elem = data['elem']
        wtype = doc.GetElement(elem.GetTypeId())
        wname = wtype.get_Parameter(DB.BuiltInParameter.SYMBOL_NAME_PARAM).AsString() if wtype and wtype.get_Parameter(DB.BuiltInParameter.SYMBOL_NAME_PARAM) else getattr(elem, 'Name', '')
        wfam = wtype.FamilyName if hasattr(wtype, 'FamilyName') else ""
        
        full_name = (wname + " " + wfam).lower()
        # EXCLUSION: Skip LW and SW walls
        if "lw" in full_name or "sw" in full_name:
            continue
            
        walls_missing.append((wid, wname, data['over_tags']))

print("\n--- RESULTS FOR VIEW: {} ---".format(active_view.Name))
print("Columns missing HPCE_Column_Size Tag:", len(cols_missing))
for cid, ename, overs in cols_missing:
    print("  Column ID: {} | Type: {} | OVER Tags: {}".format(cid, ename, overs))

print("Walls (excl. LW/SW) missing HPCE_Wall Length Tag:", len(walls_missing))
for wid, wname, overs in walls_missing:
    print("  Wall ID: {} | Type: {} | OVER Tags: {}".format(wid, wname, overs))
```
