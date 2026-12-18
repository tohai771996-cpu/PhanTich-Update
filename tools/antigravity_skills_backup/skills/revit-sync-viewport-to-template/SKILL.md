---
name: revit-sync-viewport-to-template
description: Đồng bộ vị trí khung Viewport, vị trí View Title (Name label), độ dài gạch chân và kiểu Viewport Type của các view trên các Sheet theo Viewport mẫu trên Sheet tham chiếu trong Revit. Đánh thức/Kích hoạt khi người dùng yêu cầu 'đồng bộ view trên sheet theo view sheet mẫu', 'đồng bộ viewport', hoặc 'căn chỉnh keyplan trên sheet'.
---

# Đồng bộ View/Viewport trên Sheet theo View Sheet mẫu (Revit API)

Kỹ năng này giúp tự động quét, chèn (place) và đồng bộ tất cả các thuộc tính định vị của Viewport trên các Sheet mục tiêu dựa trên các thông số chuẩn từ một Viewport mẫu trên Sheet tham chiếu (ví dụ: Sheet S210).

## Các tính năng chính (Capabilities)

1. **Quét & Tìm kiếm (Scan & Identify):**
   - Đọc các thông số của Viewport mẫu trên Sheet tham chiếu:
     - Tọa độ tâm Viewport: `ref_center = ref_vp.GetBoxCenter()`
     - Độ lệch tiêu đề View Title: `ref_offset = ref_vp.LabelOffset`
     - Độ dài đường gạch chân tiêu đề: `ref_length = ref_vp.LabelLineLength`
     - Kiểu Viewport Type ID: `ref_type_id = ref_vp.GetTypeId()`
   - Quét các Sheet mục tiêu và các View chưa đặt (Unplaced Views) hoặc Viewport đã có sẵn.

2. **Tự động Chèn View chưa đặt (Place Unplaced Views):**
   - Nếu View chưa được chèn lên Sheet:
     - Tạo Viewport mới bằng `Viewport.Create(doc, sheet.Id, view.Id, ref_center)`.

3. **Đồng bộ vị trí & Thuộc tính Viewport (Sync Position & Properties):**
   - Di chuyển tâm Viewport: `vp.SetBoxCenter(ref_center)`.
   - Căn chỉnh độ lệch tiêu đề: `vp.LabelOffset = ref_offset`.
   - Căn chỉnh chiều dài đường gạch: `vp.LabelLineLength = ref_length`.
   - Thay đổi kiểu Viewport Type (ví dụ `Title ONLY`): `vp.ChangeTypeId(target_type_id)`.

---

## Mẫu kịch bản IronPython thực thi qua Revit REST API (`http://127.0.0.1:48884/revit_mcp/execute_code/`)

```python
import clr
clr.AddReference('RevitAPI')
from Autodesk.Revit.DB import *

# 1. Lấy thông số từ Viewport mẫu trên Sheet tham chiếu (vd: S210)
ref_sheet_num = "S210"
sheets = FilteredElementCollector(doc).OfClass(ViewSheet).ToElements()
ref_sheet = next((s for s in sheets if s.SheetNumber == ref_sheet_num), None)

ref_vp = None
if ref_sheet:
    for vpid in ref_sheet.GetAllViewports():
        vp = doc.GetElement(vpid)
        v = doc.GetElement(vp.ViewId)
        if v and "KEY PLAN" in v.Name.upper():
            ref_vp = vp
            break

if ref_vp:
    ref_center = ref_vp.GetBoxCenter()
    ref_offset = ref_vp.LabelOffset
    ref_length = ref_vp.LabelLineLength
    ref_type_id = ref_vp.GetTypeId() # Hoặc chỉ định cụ thể ID kiểu 'Title ONLY'

    # 2. Danh sách Sheet & View cần đồng bộ
    # (Mapping giữa tên View và Mã Sheet)
    mapping = {
        "LEVEL 1 KEY PLAN SHEET 1": "S224",
        "LEVEL 1 KEY PLAN SHEET 2": "S225",
        # ... các cặp View -> Sheet khác
    }

    sheets_dict = {s.SheetNumber: s for s in sheets}
    all_views = FilteredElementCollector(doc).OfClass(View).ToElements()
    views_dict = {v.Name.upper(): v for v in all_views if not v.IsTemplate}

    for view_name, sheet_num in mapping.items():
        sheet = sheets_dict.get(sheet_num)
        view = views_dict.get(view_name.upper())

        if sheet and view:
            # Nếu view chưa có trên sheet -> Tạo mới
            vp = None
            for vpid in sheet.GetAllViewports():
                curr_vp = doc.GetElement(vpid)
                if curr_vp.ViewId == view.Id:
                    vp = curr_vp
                    break
            
            if not vp:
                vp = Viewport.Create(doc, sheet.Id, view.Id, ref_center)
            
            # Đồng bộ vị trí & thuộc tính
            vp.SetBoxCenter(ref_center)
            vp.LabelOffset = ref_offset
            vp.LabelLineLength = ref_length
            vp.ChangeTypeId(ref_type_id)
            print("Successfully synced viewport on sheet: " + sheet_num)
```
