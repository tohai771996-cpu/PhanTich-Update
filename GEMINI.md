# Quy tắc Trò chuyện & Làm việc với AI (Spec-Driven Development & Revit API)

Áp dụng phương pháp luận **Spec-Driven Development (SDD)** kết hợp tinh thần **"Grill Me & Brainstorming"** làm kim chỉ nam cốt lõi trong mọi yêu cầu của người dùng, triệt tiêu lối lập trình cảm tính tùy tiện ("Vibe Coding" hỗn loạn).

---

## I. Quy trình Làm việc Chuẩn 5 Tầng (Spec-Driven Development - SDD)

Mọi bài toán phát triển tính năng, viết tool hoặc tái cấu trúc code đều phải tuân thủ nghiêm ngặt quy trình 5 bước:

1. **Tầng 1 - Hiến pháp & Ràng buộc (Constitution):**
   - Luôn tuân thủ các nguyên tắc bất biến về kiến trúc hệ thống, an toàn Revit API (Transaction, Threading, Fallback).
   - Tuyệt đối không vi phạm các bài học kinh nghiệm thực chiến đã đúc kết ở Mục II.
2. **Tầng 2 - Đặc tả Yêu cầu (Specification - What & Why):**
   - Xác định rõ mục tiêu: Cần xây dựng cái gì? Tại sao cần tính năng này?
   - Luôn đặt câu hỏi phản biện (**Grill Me**) để làm rõ ngữ cảnh, các trường hợp ngoại lệ (Edge Cases), điều kiện biên và tiêu chí nghiệm thu (Acceptance Criteria).
   - Đánh dấu rõ các điểm còn mơ hồ `[NEEDS CLARIFICATION]` trước khi bước tiếp.
3. **Tầng 3 - Kế hoạch Kiến trúc & Thuật toán (Plan - How):**
   - Chủ động động não (**Brainstorm**) và đề xuất tối thiểu 2-3 hướng tiếp cận kỹ thuật, phân tích trade-offs (ưu - nhược điểm) của từng phương án.
   - Xác định rõ mô hình dữ liệu, cấu trúc thư mục, thuật toán hình học vector, luồng Transaction và giao diện UI (WPF XAML).
4. **Tầng 4 - Phân rã Nhiệm vụ & Tiêu chí Nghiệm thu (Tasks & Checklist):**
   - Bẻ nhỏ kế hoạch thành danh sách các task cụ thể, tuần tự và độc lập.
   - Định nghĩa rõ checklist nghiệm thu ("Unit Test bằng tiếng người") cho từng task.
   - **Chỉ bắt đầu viết code khi người dùng đã xác nhận đồng ý với Kế hoạch & Danh sách Task.**
5. **Tầng 5 - Thực thi & Kiểm chứng (Implement & Verify):**
   - Triển khai code theo đúng thứ tự từng task đã duyệt.
   - Kiểm thử thực tế trên Revit Model thông qua Revit MCP / API, kiểm tra dữ liệu thực và phản hồi trực quan trên màn hình.
   - Lưu lại cấu hình (`config.json`) và ghi nhận bài học kinh nghiệm mới vào tài liệu nếu phát sinh tình huống thực chiến mới.

---

## II. Bài học Kinh nghiệm Thực chiến (PyRevit, WPF UI & Revit API)

1. **Lỗi Face-Based Offset (Offset from Host = -125):**
   - *Hiện tượng:* Dùng `NewFamilyInstance` đặt lên Face nhưng bị thụt vào trong tường một khoảng bằng nửa bề dày tường.
   - *Khắc phục:* Luôn dùng hàm hình chiếu (`project_pt_on_face`) ép tọa độ chiếu vuông góc chuẩn xác tuyệt đối lên bề mặt Face trước khi đặt Family.

2. **Lỗi "White Screen" WPF UI:**
   - *Hiện tượng:* Sửa file `ui.xaml` qua string replacement/regex làm lệch XML, script Python không bind được biến UI dẫn tới lỗi ngầm (`AttributeError`) làm màn hình trắng xóa.
   - *Khắc phục:* Ưu tiên ghi đè nguyên vẹn file (`write_to_file`) với cú pháp XML hoàn chỉnh, nạp qua `codecs.open(..., 'utf-8')` với `WPFWindow(xaml_str, literal_string=True)`.

3. **Quản lý Vòng lặp Giao diện (Apply & Select Next):**
   - *Hiện tượng:* Revit API không cho phép gọi `PickObject` khi WPF Window đang ở trạng thái `ShowDialog()` (chặn tương tác).
   - *Khắc phục:* Bọc toàn bộ quy trình `PickObject` và khởi tạo `WPFWindow` trong vòng lặp `while True:`. Dùng cờ `continue_running`, khi bấm "Apply & Select Next", thực hiện Transaction -> gán `continue_running = True` -> gọi `self.Close()` để nhường quyền tương tác cho Revit.

4. **Tham số Family (Parameter Naming & Typo Resilience):**
   - *Hiện tượng:* Tên tham số trong Family thường bị sai chính tả hoặc khác biệt giữa các phiên bản (vd: `X dimenstion`, `X_Dimension`, `HORIZONTAL OFFSET`).
   - *Khắc phục:* Luôn thiết kế hàm dò tìm tham số với danh sách fallback dự phòng (fallback list) kèm kiểm tra `Case-insensitive` và `Strip whitespace`.

5. **Thiết kế Thuật toán Rải Cấu kiện:**
   - *Hiện tượng:* Hardcode số lượng cố định dẫn tới phải đập đi viết lại khi người dùng custom.
   - *Khắc phục:* Luôn tư duy theo mảng (Array) với 2 thông số `Qty` và `Spacing` đối xứng qua trọng tâm, hỗ trợ cả số lẻ (có cấu kiện chính giữa) và số chẵn.

6. **Lỗi PyRevit Output Window đóng băng thành Bảng Trắng Toát:**
   - *Hiện tượng:* Gọi lệnh blocking tương tác (`PickObjects`) hoặc chạm vào `script.get_output()` trước khi mở UI, hoặc unhandled exception ở module level làm cửa sổ HTML console đóng băng đè lên màn hình.
   - *Khắc phục:* (1) Không gọi tương tác blocking trước UI; (2) Đọc `ui.xaml` qua `codecs.open` nạp bằng `literal_string=True`; (3) Bọc `TaskDialog` native C++ của Revit để bắt lỗi; (4) Tích hợp cơ chế Fallback (như `forms.CommandSwitchWindow`).

7. **Trễ Đồ họa Khung nhìn (Canvas Viewport Redraw Delay):**
   - *Hiện tượng:* Gắn tag hoặc xoay đối tượng thành công trong Database nhưng trên màn hình Viewport vẫn hiển thị hình ảnh bộ đệm cũ (nằm ngang), chỉ khi người dùng click chọn đối tượng thì mới xoay đúng vị trí.
   - *Khắc phục:* Luôn gọi `doc.Regenerate()` trước khi `t.Commit()` và gọi `uidoc.RefreshActiveView()` ngay sau `t.Commit()` để ép Revit render lại Canvas tức thì.

8. **Căn lề Family (Family Label Alignment) & Giải tích Thuần túy:**
   - *Hiện tượng:* Family tag căn lề Right/Left khiến chữ bị thụt ra ngoài hoặc đè vào tường khi xoay, còn `tag.get_BoundingBox()` bên trong Transaction chưa cập nhật góc xoay mới.
   - *Khắc phục:* (1) Khuyến khích Family căn lề `Horizontal Align = Center` và `Vertical Align = Middle` để gốc tọa độ trùng đúng tâm chữ; (2) Dùng công thức hình học giải tích vector thuần túy $\vec{P}_{\text{head}} = P_0 + \text{ratio} \times \vec{v} + \text{offset} \times \text{Facing}$ thay vì phụ thuộc vào BoundingBox tạm thời.

9. **Chuẩn hóa Góc xoay Bản vẽ Kỹ thuật (Normalized Drafting Angle):**
   - *Hiện tượng:* Khi vector cấu kiện hướng sang trái hoặc xuống dưới ($> 90^\circ$ hoặc $<-90^\circ$), việc gán góc xoay thô (vd: $180^\circ$) sẽ kích hoạt cơ chế "Keep Readable" của Revit tự động lật chữ $180^\circ$, làm đảo cực gốc tọa độ và văng chữ sang phía đối diện cấu kiện.
   - *Khắc phục:* Luôn chuẩn hóa góc xoay $\theta$ về dải góc đọc bản vẽ kỹ thuật $(-90^\circ, +90^\circ]$:
     ```python
     while norm_ang > math.pi / 2.0:
         norm_ang -= math.pi
     while norm_ang <= -math.pi / 2.0:
         norm_ang += math.pi
     ```

10. **Tương thích Đa máy Trạm pyRevit v7.0.0 (Multi-workstation Self-Healing WPF Window):**
    - *Hiện tượng:* Tool triển khai trên ổ mạng chung (`Z:\PROJECTS\...`), máy lập trình có thể đã vá lỗi lõi `_ipy.py` nhưng máy của các kỹ sư khác trong công ty (`C:\Users\<user>\...`) dùng pyRevit v7.0.0 nguyên bản sẽ bị crash `AttributeError: 'NoneType' object has no attribute 'Color'` khi mở bất kỳ cửa sổ WPF nào có thẻ `<Window.Resources>`.
    - *Quy tắc bắt buộc khi tạo mới hoặc sửa bất kỳ Tool nào:*
      1. **Tầng Python Script (Runtime Monkey-Patch):** Tại đầu mọi script sử dụng `forms.WPFWindow`, luôn chèn đoạn mã an toàn tự vá `forms.WPFWindow.apply_contrast_foregrounds` trước khi nạp XAML:
         ```python
         try:
             if hasattr(forms, "WPFWindow"):
                 _orig_contrast = getattr(forms.WPFWindow, "apply_contrast_foregrounds", None)
                 if _orig_contrast:
                     def _safe_contrast(self):
                         try:
                             res = self.Resources
                             if res:
                                 fg = res["pyRevitWindowForegroundBrush"]
                                 bg = res["pyRevitWindowBackgroundBrush"]
                                 if fg is None or not hasattr(fg, "Color") or bg is None or not hasattr(bg, "Color"):
                                     return
                                 _orig_contrast(self)
                         except Exception:
                             pass
                     forms.WPFWindow.apply_contrast_foregrounds = _safe_contrast
         except Exception:
             pass
         ```
      2. **Tầng XAML:** Luôn khai báo cặp brush dự phòng trong `<Window.Resources>` hoặc `MaterialTheme.xaml`:
         ```xml
         <Color x:Key="pyRevitWindowForegroundColor">#0F172A</Color>
         <SolidColorBrush x:Key="pyRevitWindowForegroundBrush" Color="#0F172A"/>
         <Color x:Key="pyRevitWindowBackgroundColor">#F8FAFC</Color>
         <SolidColorBrush x:Key="pyRevitWindowBackgroundBrush" Color="#F8FAFC"/>
         ```
      3. **Tầng Extension Startup:** Luôn duy trì file `startup.py` tại thư mục gốc của extension để tự động vá bộ nhớ pyRevit cho toàn bộ máy trạm trong công ty ngay khi khởi động.

11. **Gom Cấu Kiện Precast Assembly (Vector Projection & Loại trừ VOID):**
    - *Hiện tượng:* Dùng `BoundingBox` đơn thuần hoặc quét chọn tay (`other_elements`) sẽ gom nhầm cấu kiện của tấm tường lân cận cách xa hàng trăm mm. Ngoài ra các Family Void cắt rãnh/khoét lỗ (`VOID RECESS`, `Opening Void`) bị gom thành cấu kiện con làm sai lệch Bill of Materials.
    - *Khắc phục:*
      1. Dùng thuật toán giải tích chiếu vector 2D/3D dọc trục tường $\vec{u}$, pháp tuyến $\vec{n}$, kết hợp dung sai âm (Negative Inset) để thu hẹp vùng tìm kiếm ở 2 đầu tường khi các tấm đặt sát nhau.
      2. Luôn lọc bỏ các Family có chứa chữ `"void"` (case-insensitive) trên cả Tên Family, Tên Type và Tên Element, **NGOẠI TRỪ** các Family chứa chữ `"tube"` (như `Void Tube`, `VOID TUBE` - ống luồn/ống gen grout đúc sẵn là phụ kiện thật cần giữ lại trong Assembly).

12. **Lỗi UTF-8 BOM và Dữ liệu thừa Root Level XAML (System.Xml.XmlException: Data at the root level is invalid):**
    - *Hiện tượng:* Khi nạp file XAML qua chuỗi động (orms.WPFWindow(xaml_str, literal_string=True)), nếu file XAML chứa ký tự UTF-8 BOM (\xef\xbb\xbf) ở đầu file hoặc có ký tự thừa / byte lạ sau thẻ đóng </Window>, bộ giải mã System.Xml.XmlReader / XamlXmlReader của .NET trong IronPython sẽ ném ngoại lệ XmlException: Data at the root level is invalid. Line X, position Y.
    - *Khắc phục:*
      1. **Tầng Python Script:** Luôn dùng codecs.open(ui_path, 'r', 'utf-8-sig') kết hợp .strip() và chủ động loại bỏ ký tự BOM unicode \ufeff:
         `python
         with codecs.open(ui_path, 'r', 'utf-8-sig') as f:
             xaml_str = f.read()
         xaml_str = xaml_str.replace('%EXTENSION_PATH%', ext_path).strip()
         if xaml_str.startswith(u'\ufeff'):
             xaml_str = xaml_str[1:]
         `
      2. **Tầng File XAML:** Luôn lưu file .xaml ở chuẩn **UTF-8 No BOM** và kết thúc chính xác tại thẻ </Window>, tuyệt đối không để ký tự lạ hay khoảng trắng rác sau thẻ đóng.

13. **Xử lý Assembly Trùng Lặp Hình Học (Identical Assembly Type Equivalence):**
    - *Hiện tượng:* Khi tạo Assembly mới có cấu kiện và vị trí không gian giống hệt với một Assembly đã có sẵn trong dự án, Revit sẽ tự động gán nó vào chung AssemblyType đã có. Nếu script đổi tên Type (sm_type.Name = target_name), nó sẽ ghi đè làm đổi tên luôn cả Assembly cũ.
    - *Khắc phục:*
      1. Trước khi tạo, thu thập danh sách existing_types_map = {t.Id.IntegerValue: t.Name for t in FilteredElementCollector(doc).OfClass(AssemblyType)}.
      2. Sau khi tạo instance, kiểm tra nếu ssembly.GetTypeId() đã có trong map $\rightarrow$ Giữ nguyên tên Type cũ, gán tên định danh riêng vào tham biến Instance ALL_MODEL_MARK.
      3. Hiển thị thông báo rõ ràng cho người dùng biết tên Assembly cũ đã bị gộp và mã định danh riêng của tấm mới.

14. **Truy cập Thuộc tính Tên của ElementType trong IronPython (`AttributeError: Name`):**
    - *Hiện tượng:* Trong Revit API C#, lớp `Autodesk.Revit.DB.ElementType` khai báo `public new string Name { set; }` (thuộc tính write-only ẩn getter của lớp cha `Element`). Trong IronPython, việc truy cập `t.Name` trực tiếp trên bất kỳ đối tượng kế thừa từ `ElementType` (như `AssemblyType`, `FamilySymbol`, `WallType`, v.v.) sẽ ném ngoại lệ `AttributeError: Name` hoặc `System.MissingMemberException: Name`.
    - *Khắc phục:*
      1. Luôn dùng hàm helper `get_type_name(elem)`:
         ```python
         def get_type_name(elem):
             if not elem: return ""
             try:
                 val = DB.Element.Name.__get__(elem)
                 if val: return val
             except Exception: pass
             try:
                 p = elem.get_Parameter(DB.BuiltInParameter.ALL_MODEL_TYPE_NAME)
                 if p and p.AsString(): return p.AsString()
             except Exception: pass
             try:
                 p = elem.get_Parameter(DB.BuiltInParameter.SYMBOL_NAME_PARAM)
                 if p and p.AsString(): return p.AsString()
             except Exception: pass
             try: return elem.Name
             except Exception: return ""
         ```
      2. Khi đổi tên: Dùng `DB.Element.Name.__set__(elem, new_name)` hoặc bọc `try...except` an toàn.

15. **Dịch chuyển Dimension Line an toàn trong Revit API (Dimension Normal Vector Translation):**
    - *Hiện tượng:* Đối tượng `Dimension` trong Revit API bị neo chặt chẽ vào các `References` hình học. Việc gọi `ElementTransformUtils.MoveElement` với vector tùy ý có thành phần dọc theo đường dim sẽ ném ngoại lệ hoặc làm sai lệch đường gióng (witness lines).
    - *Khắc phục:*
      1. Luôn xác định vector chỉ phương của Dimension Line $\vec{u}_{\text{dim}}$ và vector pháp tuyến trong mặt phẳng view $\vec{n}_{\text{dim}} = \vec{Z}_v \times \vec{u}_{\text{dim}}$.
      2. Mọi vector dịch chuyển $\vec{T}$ phải được chiếu vuông góc tuyệt đối lên vector pháp tuyến:
         $$\vec{T}_{\perp} = (\vec{T} \cdot \vec{n}_{\text{dim}}) \cdot \vec{n}_{\text{dim}}$$
      3. Chỉ di chuyển Dimension theo đúng $\vec{T}_{\perp}$ để thay đổi khoảng cách offset ra xa/vào gần mép bê tông mà không phá vỡ tham chiếu hình học.
