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
    - *Hiện tượng:* Tool triển khai trên ổ mạng chung (`Z:\PROJECTS\...`), máy lập trình có thể đã vá lỗi lõi `_ipy.py` nhưng máy của các kỹ sư khác trong công ty (`C:\Users\<user>\...`) dùng pyRevit v7.0.0 nguyên bản sẽ bị crash `AttributeError: 'NoneType' object has no attribute 'Color'` khi mở bất kỳ cửa sổ WPF nào có thẻ `<Window.Resources><ResourceDictionary>` (làm ghi đè `self.Resources`). Ngược lại, nếu đặt trực tiếp `<Color x:Key="pyRevitWindowForegroundColor">` vào `<Window.Resources>` mà **thiếu** thẻ `<ResourceDictionary>` bọc ngoài, WPF sẽ gọi `.Add()` vào `self.Resources` sẵn có của `pyRevit` và ném lỗi `System.ArgumentException: Item has already been added`.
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
      2. **Tầng XAML:**
         - Nếu file XAML **không có** `<Window.Resources>`, **KHÔNG** tự ý thêm `<Window.Resources>` (vì `pyRevit` đã tự nạp sẵn các key này trước khi `LoadComponent`).
         - Nếu file XAML **có** sử dụng `<Window.Resources>`, **BẮT BUỘC** phải bọc trong thẻ `<ResourceDictionary>`:
         ```xml
         <Window.Resources>
             <ResourceDictionary>
                 <Color x:Key="pyRevitWindowForegroundColor">#0F172A</Color>
                 <SolidColorBrush x:Key="pyRevitWindowForegroundBrush" Color="#0F172A"/>
                 <Color x:Key="pyRevitWindowBackgroundColor">#F8FAFC</Color>
                 <SolidColorBrush x:Key="pyRevitWindowBackgroundBrush" Color="#F8FAFC"/>
             </ResourceDictionary>
         </Window.Resources>
         ```
      3. **Tầng Extension Startup:** Luôn duy trì file `startup.py` tại thư mục gốc của extension để tự động vá bộ nhớ pyRevit cho toàn bộ máy trạm trong công ty ngay khi khởi động.

11. **Gom Cấu Kiện Precast Assembly (Vector Projection & Loại trừ VOID):**
    - *Hiện tượng:* Dùng `BoundingBox` đơn thuần hoặc quét chọn tay (`other_elements`) sẽ gom nhầm cấu kiện của tấm tường lân cận cách xa hàng trăm mm. Ngoài ra các Family Void cắt rãnh/khoét lỗ (`VOID RECESS`, `Opening Void`) bị gom thành cấu kiện con làm sai lệch Bill of Materials.
    - *Khắc phục:*
      1. Dùng thuật toán giải tích chiếu vector 2D/3D dọc trục tường $\vec{u}$, pháp tuyến $\vec{n}$, kết hợp dung sai âm (Negative Inset) để thu hẹp vùng tìm kiếm ở 2 đầu tường khi các tấm đặt sát nhau.
      2. Luôn lọc bỏ các Family có chứa chữ `"void"` (case-insensitive) trên cả Tên Family, Tên Type và Tên Element, **NGOẠI TRỪ** các Family chứa chữ `"tube"` (như `Void Tube`, `VOID TUBE` - ống luồn/ống gen grout đúc sẵn là phụ kiện thật cần giữ lại trong Assembly).

12. **Lỗi UTF-8 BOM và Dữ liệu thừa Root Level XAML (System.Xml.XmlException: Data at the root level is invalid):**
    - *Hiện tượng:* Khi nạp file XAML qua chuỗi động (`forms.WPFWindow(xaml_str, literal_string=True)`), nếu file XAML chứa ký tự UTF-8 BOM (`\xef\xbb\xbf`) ở đầu file hoặc có ký tự thừa / byte lạ sau thẻ đóng `</Window>`, bộ giải mã `System.Xml.XmlReader` / `XamlXmlReader` của .NET trong IronPython sẽ ném ngoại lệ `XmlException: Data at the root level is invalid. Line X, position Y`.
    - *Khắc phục:*
      1. **Tầng Python Script:** Luôn dùng `codecs.open(ui_path, 'r', 'utf-8-sig')` kết hợp `.strip()` và chủ động loại bỏ ký tự BOM unicode `\ufeff`:
         ```python
         with codecs.open(ui_path, 'r', 'utf-8-sig') as f:
             xaml_str = f.read()
         xaml_str = xaml_str.replace('%EXTENSION_PATH%', ext_path).strip()
         if xaml_str.startswith(u'\ufeff'):
             xaml_str = xaml_str[1:]
         ```
      2. **Tầng File XAML:** Luôn lưu file `.xaml` ở chuẩn **UTF-8 No BOM** và kết thúc chính xác tại thẻ `</Window>`, tuyệt đối không để ký tự lạ hay khoảng trắng rác sau thẻ đóng.

13. **Xử lý Assembly Trùng Lặp Hình Học (Identical Assembly Type Equivalence):**
    - *Hiện tượng:* Khi tạo Assembly mới có cấu kiện và vị trí không gian giống hệt với một Assembly đã có sẵn trong dự án, Revit sẽ tự động gán nó vào chung `AssemblyType` đã có. Nếu script đổi tên Type (`asm_type.Name = target_name`), nó sẽ ghi đè làm đổi tên luôn cả Assembly cũ.
    - *Khắc phục:*
      1. Trước khi tạo, thu thập danh sách `existing_types_map = {t.Id.IntegerValue: t.Name for t in FilteredElementCollector(doc).OfClass(AssemblyType)}`.
      2. Sau khi tạo instance, kiểm tra nếu `assembly.GetTypeId()` đã có trong map $\rightarrow$ Giữ nguyên tên Type cũ, gán tên định danh riêng vào tham biến Instance `ALL_MODEL_MARK`.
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

16. **Lỗi `Dimension.Origin` trên Chuỗi Dim Nhiều Đoạn (`SpotDimension has more than one segments.`):**
    - *Hiện tượng:* Trong Revit API C++, việc gọi thuộc tính `dim.Origin` trên một chuỗi `Dimension` liên tục có từ 2 đoạn trở lên (`dim.Segments.Size > 0` / `dim.NumberOfSegments > 1`) sẽ ném ngoại lệ `Autodesk.Revit.Exceptions.InvalidOperationException: Thrown when: <ul> <li>SpotDimension has more than one segments.</li> </ul>` (thông báo lỗi nội bộ của Revit dùng nhầm chữ `SpotDimension`). Ngoài ra, hàm `getattr(obj, "Origin", None)` trong IronPython chỉ bắt `AttributeError` chứ **không** bắt `InvalidOperationException`.
    - *Khắc phục:*
      1. Không bao giờ gọi trực tiếp `dim.Origin` cho chuỗi Dim nhiều đoạn. Luôn lấy tọa độ điểm nằm trên đường Dim thông qua `dim.Curve.Origin` (đối với `Line` không giới hạn), hoặc `dim.Segments.get_Item(0).Origin`, chỉ fallback về `dim.Origin` bên trong khối `try...except Exception:`.
      2. Sử dụng hàm bọc `safe_getattr(obj, attr, default)` có `try...except Exception:` thay cho `getattr()` thuần khi truy xuất thuộc tính của đối tượng Revit API.

17. **Bảo toàn `DB.Group` (2D Detail Group), Xoay Trục 2D khi `CopyElements` & Chống Kéo Giãn Đoạn Nối `DetailCurve`:**
    - *Hiện tượng:*
      1. Nếu thu thập phần tử 2D trong view mà chỉ lấy `DetailCurve`, `TextNote`, `FilledRegion`, `FamilyInstance` và không kiểm tra `el.GroupId`, Revit sẽ copy từng phần tử con rời rạc khiến mọi `2D Detail Group` (như `**SECTION CP1_200`, `SECTION A-200`, `U-BAR PINK`) bị bung (ungroup) hoàn toàn sang view mới.
      2. Khi dùng `ElementTransformUtils.CopyElements(view_src, ids, view_dst, Transform.Identity, opts)` để sao chép các phần tử 2D hoặc `DB.Group` vào một mặt cắt ngang (`ViewDirection = (0, 0, -1)`) có `RightDirection` bị xoay góc bất kỳ trong mặt phẳng XY, Revit tự động dán theo hệ trục World `(-1, 0, 0)` thay vì `view_dst.RightDirection`, khiến hình 2D/Group bị xoay lệch góc. Nếu toàn bộ `DetailCurve` nằm gọn bên trong `DB.Group` mà chỉ dò góc trên `DetailCurve` độc lập thì `delta_ang = 0.0` (Group không được xoay).
      3. Khi dịch chuyển từng đoạn `DetailCurve` nối tiếp nhau (`MoveElement` từng phần tử), tính năng tự động bắt dính đầu mút (endpoint auto-join) của Revit sẽ kéo giãn đoạn liền kề trước khi kịp đọc `BoundingBox` của nó. Ngoài ra, `group.get_BoundingBox(view)` trả về khung AABB theo hệ trục World nên bị phình kích thước khi tấm tường đặt nghiêng.
    - *Khắc phục:*
      1. Thu thập trực tiếp `DB.Group` (`el.OwnerViewId == view_src.Id` hoặc `el.ViewSpecific`) vào danh sách copy, đồng thời bỏ qua mọi phần tử con có `el.GroupId != ElementId.InvalidElementId`.
      2. Đo góc lệch $\Delta\theta = \theta_s - \theta_d$ của vector định hướng 2D chiếu lên hệ trục `(RightDirection, UpDirection)` từ `DetailCurve` độc lập, phần tử con `DetailCurve` bên trong `el.GetMemberIds()` của `DB.Group`, **vector `HandOrientation` / `LocationCurve` của `DB.FamilyInstance`, hoặc đoạn biên đầu tiên trong `el.GetBoundaries()` của `DB.FilledRegion`** (đặc biệt quan trọng cho các mặt cắt chi tiết `View C`, `View B` chỉ chứa `FilledRegion` và `2D FamilyInstance` mà không có `DetailCurve`), sau đó gọi `ElementTransformUtils.RotateElements` cho toàn bộ `pasted_ids`.
      3. Tính khung bao 2D `(u0, u1, v0, v1)` của `DB.Group` bằng hợp (union) tọa độ chiếu `(vr, vu)` của các phần tử con `GetMemberIds()`, dùng `GeometryCurve.Tessellate()` cho `DetailCurve` và `el.GetBoundaries()` cho `DB.FilledRegion` để triệt tiêu sai số khung AABB World; giữ mỗi `DB.FilledRegion`, `DB.FamilyInstance`, `DB.Group` làm neo độc lập (`_is_solo_anchor`), gom cụm liên thông (connected clusters) cho các nét rời và gọi `ElementTransformUtils.MoveElements` đồng thời cho cả cụm.

18. **Lọc Tham Chiếu Rác `:CUT_EDGE` & Đa Tham Chiếu Trên Cùng 1 FamilyInstance Trong Chuỗi Dim:**
    - *Hiện tượng:*
      1. Một số chuỗi `Dimension` trong bản vẽ mẫu Precast chứa các tham chiếu rác `:CUT_EDGE` ẩn (không tạo ra đoạn dim thực trên bản vẽ mẫu hoặc trỏ về gốc tọa độ `(0, 0, 0)`), khi tái tạo trên tấm mới sẽ sinh ra đoạn dim khổng lồ (`> 30,000 mm`) hoặc đoạn `0 mm`.
      2. Một phụ kiện đơn lẻ (như bản mã `Cast-in Plate CP1` hoặc `Ferrule`) thường được bắt dim cả 2 mép (`:100:SURFACE` và `:95:SURFACE`) trong cùng một chuỗi dim; nếu gom nhóm và khử trùng lặp theo `ElementId` hoặc tên Family sẽ làm mất các đoạn dim bề rộng bản mã (`200`, `50`).
    - *Khắc phục:*
      1. Kiểm tra tọa độ thực của các `DimensionSegment` (`seg.Origin`, `seg.Value`) trong phạm vi `span` của tấm Panel mẫu và loại bỏ mọi tham chiếu tường `:CUT_EDGE` dư thừa khi hai biên `min_c` / `max_c` đã có mặt phẳng `:SURFACE` đại diện.
      2. Lưu trữ danh sách có thứ tự các cặp `(sub_role, stable_suffix)` trên từng `ElementId` để tái tạo chính xác tất cả các mặt tham chiếu trên cùng một phụ kiện theo đúng trình tự hình học.

19. **Tổng hợp Bộ View Assembly theo Hệ Trục Địa Phương Của Tấm Tường 3D (3D Wall-Frame View Synthesis):**
    - *Hiện tượng:*
      1. Khi tạo Assembly mới bằng `AssemblyInstance.Create`, hệ trục `AssemblyInstance.GetTransform()` mặc định của Revit thường giữ nguyên theo trục World `BasisX = (1, 0, 0)` thay vì xoay theo phương tấm tường nghiêng. Do đó, việc gọi `AssemblyViewUtils.CreateDetailSection` đơn thuần sẽ tạo ra các view bị lệch góc so với tấm tường, đồng thời mặt phẳng cắt (`Origin`) và vùng cắt (`CropBox`) của các mặt cắt chi tiết (như `Section A` tỷ lệ 1:20 và `Section B` trích chi tiết 1:10) không đi qua đúng cao độ bản mã/rãnh âm.
      2. Trong quy ước đặt tên Shop Drawing Precast, mặt đứng chính của tấm tường thường được đặt tên là `PLAN - <ASM>` (`PLAN AS CAST`) và `REO - <ASM>` (`REINFORCEMENT PLAN`), trong khi `A - <ASM>` và `B - <ASM>` lại là hai mặt cắt ngang nhìn từ trên xuống (`ViewDirection = (0, 0, -1)`). Nếu nhận diện hướng view dựa theo chữ `"plan"` trong tên view sẽ tạo nhầm mặt bằng đỉnh thay vì mặt đứng chính.
    - *Khắc phục:*
      1. Tuyệt đối không đoán hướng view qua tên chuỗi (`"plan"`, `"section a"`). Luôn xây dựng hệ cơ sở trực chuẩn địa phương 3D của tấm tường $(\vec{W}_x, \vec{W}_y, \vec{W}_z)$ với $\vec{W}_z = (0, 0, 1)$, $\vec{W}_y$ hướng ra ngoài từ **mặt AS CAST thực tế** (xác định bằng thuật toán chấm điểm vị trí các phụ kiện bề mặt `bracing`, `prop`, `strongback`, `cast in plate`, `cp1`, `cip`, `recess`, `dowel`, `ferrule` so với tâm tường dọc theo `wall.Orientation`, fallback về $-\text{wall.Orientation}$ nếu không có phụ kiện lệch tâm, giúp miễn nhiễm hoàn toàn khi người vẽ model quên bấm Flip `wall.Orientation`), và $\vec{W}_x = \vec{W}_z \times \vec{W}_y$. Chiếu bộ trục $(\vec{R}_s, \vec{U}_s, \vec{V}_s)$ của từng view mẫu lên $(\vec{W}_{x,s}, \vec{W}_{y,s}, \vec{W}_{z,s})$ và tái tạo chính xác $(\vec{R}_d, \vec{U}_d, \vec{V}_d)$ theo $(\vec{W}_{x,d}, \vec{W}_{y,d}, \vec{W}_{z,d})$.
      2. Tạo `ViewSection` bằng `ElevationBottom` (khi $|\vec{V}_d \cdot \vec{Z}| > 0.85, V_{d,z} < 0$) hoặc `ElevationFront` (khi nhìn ngang), gán đúng `ViewFamilyType` (`SECTION SHOP`), sau đó dùng `ElementTransformUtils.RotateElement` và `MoveElement` tác động trực tiếp lên phần tử `OST_Viewers` (`v.Id - 1`) để xoay góc nhìn và đặt mặt phẳng cắt (`v.Origin`), `FarClipOffset` và `CropBox` khớp 100% với tấm tường đích (giữ nguyên bề rộng vùng crop cho các mặt cắt trích chi tiết cục bộ như `Section B` 1:10).

20. **Chuẩn Hóa Bắt Dim `DetailCurve` Trong Group, Loại Trừ `:CUT_EDGE` Phản Xạ Đường Dim & Neo 2D Bất Biến Góc Xoay (Rotated Column/Panel Cloning):**
    - *Hiện tượng:*
      1. Khi `NewDimension` nhận tham chiếu chứa `:CUT_EDGE` (trên `Wall` hoặc `FamilyInstance` như ống `Grout Tube`) trong mặt cắt ngang mới khởi tạo, hoặc khi gọi `MoveElement` dựa trên `new_dim.Curve.Origin` chưa `Regenerate()`, đường dim bị bắn văng ra tọa độ $2 \times \text{Origin}$ (cách cấu kiện hàng chục feet), làm khung `Viewport.GetBoxOutline()` phình to gấp 10 lần và đẩy lệch toàn bộ vị trí Viewport trên Sheet.
      2. Trong bản vẽ cột/tường xoay nghiêng (vd: `GFC205` xoay $48.4^\circ$ clone sang `GFC212` góc $0^\circ$), khung `el.get_BoundingBox(view)` của `DB.FamilyInstance` 2D và `DB.TextNote` tính theo hệ trục World XYZ bị phình lệch, đồng thời việc gom cụm `HPCE_CD REBAR DOT` chung với chữ `TextNote` bên ngoài làm lệch vị trí chấm thép (dim lớp bê tông bảo vệ bị nhảy từ `70` thành `79`/`61` và `38`/`102`).
      3. Các chuỗi dim bước đai trong `REO` bắt trực tiếp vào các đoạn `DB.DetailCurve` nằm bên trong `2D Detail Group` (`LIGS TYPE B`), và đường dim chéo kiểm tra kích thước cột hẹp ($1000 \times 6500\text{ mm}$, có $dv = 0.9883 \ge 0.85$) bị nhận nhầm thành dim đứng `"V"`.
    - *Khắc phục:*
      1. Ưu tiên tuyệt đối `:SURFACE` (`PlanarFace`) cho các biên tường (`left_ref`, `right_ref`, `bottom_ref`, `top_ref`), loại bỏ mọi `stable_suffix` chứa `"CUT_EDGE"` trong `resolve_family_instance_ref` để fallback về mặt phẳng chuẩn `CenterLeftRight` / `CenterFrontBack`, không gọi `MoveElement` sau `NewDimension`, và luôn gọi `resync_sheet_viewport_positions` **sau khi** đã clone xong toàn bộ đối tượng 2D/Dim/Tag vào các view.
      2. Tính khung bao 2D `(u0, u1, v0, v1)` bất biến góc xoay cho `DB.FamilyInstance` từ hình học thực `GetInstanceGeometry()` + `Location` và cho `DB.TextNote` từ `el.Coord`; giữ mỗi `DB.FamilyInstance` 2D và `DB.Group` làm một cụm neo độc lập, đồng thời neo theo các mặt bậc/vai cột nội bộ (`v_faces`) khi chiều cao các đoạn thân cột thay đổi.
      3. Thu thập và ánh xạ tham chiếu `DETAIL_CURVE` cho cả đường `DetailCurve` nằm trong `DB.Group` đối với dim `"H"` / `"V"`, đồng thời nâng ngưỡng nhận diện `"H"` / `"V"` lên $du \ge 0.998$ / $dv \ge 0.998$ (kèm fallback `diag_corner_pts` cho 2 tham chiếu `DB.Wall`) để bảo toàn đường dim chéo trên cấu kiện cột mảnh.

21. **Chặn Hộp Thoại Lỗi `"One or more dimension references are or have become invalid"`, Loại Trừ Mặt Vát Nghiêng (`dot < 0.9999`) & Chống Nhảy Dải Family Vuông Góc:**
    - *Hiện tượng:*
      1. Khi `get_wall_boundary_edges` lọc `u_faces` / `v_faces` với ngưỡng nới lỏng `abs(abs(n.DotProduct(axis)) - 1.0) < 0.05` ($\cos 18.2^\circ = 0.95$), các mặt vát nghiêng của rãnh âm (như mặt vát $15.4^\circ$–$15.9^\circ$ có `dot = 0.9615..0.9639` trên tấm `234A-L2P048`) bị đưa vào `u_faces` / `v_faces`. Khi `NewDimension` kết hợp mặt phẳng nghiêng này với mặt biên trực giao (`dot = 1.0`), Revit chưa báo lỗi lúc tạo nhưng ngay khi gọi `doc.Regenerate()` sẽ bật hộp thoại chặn tương tác: `Error - cannot be ignored: One or more dimension references are or have become invalid.`
      2. Khi tấm mẫu (vd: `234B-L2P123`) có dải `LIFTER-INSERT` ở cạnh đứng bên trái (`u_norm = 0.0`) nhưng tấm đích (`234A-L2P048`) chỉ có `LIFTER-INSERT` ở cạnh ngang đỉnh (`v_norm = 1.0`), câu lệnh fallback `if not band_fams: band_fams = target_fams` làm chuỗi dim đứng bắt nhầm vào mặt phẳng tham chiếu của Lifter đỉnh (xoay $90^\circ$, song song với đường dim đứng và trùng mặt đỉnh tường `14:SURFACE`), gây lỗi tham chiếu không hợp lệ.
      3. Ngưỡng biên `0.12 ft` (`36.6 mm`) trong `extract_dimensions_blueprint` nuốt mất các bậc rãnh âm `35 mm` (`964:SURFACE`, `721:SURFACE`), biến cả hai tham chiếu của dim `35 mm` thành `WALL_MIN` / `WALL_MAX` trùng nhau. Ngoài ra, việc không gắn `IFailuresPreprocessor` vào `Transaction` khiến người dùng phải bấm `Remove Reference(s)` liên tục và cuối cùng ngoại lệ làm `t.RollBack()` mất toàn bộ Sheet và View vừa tạo.
    - *Khắc phục:*
      1. Chỉ nhận mặt phẳng `PlanarFace` trực giao tuyệt đối (`abs(abs(n.DotProduct(axis)) - 1.0) < 1e-4`) vào `u_faces` / `v_faces`, loại bỏ triệt để mọi cạnh chứa `:CUT_EDGE` khỏi `vert_edges` / `horiz_edges` trong `get_wall_boundary_edges`, và ưu tiên `u_faces` / `v_faces` (`:SURFACE`) đứng trước `vert_edges` / `horiz_edges` (`:LINEAR`) trong `resolve_wall_ref` (ngăn chặn lỗi đường dim `35 mm` ở `Section E`, `Section D` bắt nhầm `:CUT_EDGE` và bị phản xạ ra xa `-40,864 mm`). Ngoài ra, nếu chuỗi dim trên view mẫu có tham chiếu bắt vào cạnh của `DB.FilledRegion` nằm trùng bậc rãnh bê tông (như chuỗi dim 3 đoạn `50, 10, 90` ở `View C` và `95, 10, 45` ở `View B`), tự động ánh xạ tọa độ đường gióng đó thành `WALL_INTERNAL` để bắt vào cạnh bậc bê tông tương ứng trên view đích.
      2. Khi `band_fams` rỗng trên hướng `"H"` / `"V"`, tuyệt đối không fallback sang `target_fams` ở dải vuông góc; nếu toàn bộ `FAMILY` trong chuỗi dim không tồn tại trên dải tương ứng của tấm đích thì bỏ qua chuỗi dim phụ kiện đó.
      3. Thu hẹp ngưỡng nhận diện biên `WALL_MIN` / `WALL_MAX` về `0.015 ft` (`4.5 mm`) để bảo toàn các chuỗi dim bậc rãnh `15–35 mm`; đối với `SpotElevation`, dò tìm trên cả `v_faces` và `horiz_edges` (ưu tiên cạnh chứa `target_u` và lấy chính xác `LeaderShoulderPosition` / `LeaderEndPosition`) để tạo đủ cao độ cho cả mặt biên lẫn bậc rãnh `35 mm`; đồng thời luôn kiểm tra `doc.Regenerate()` + `new_dim.IsValidObject` bên trong từng `SubTransaction` và gắn `SilentFailuresPreprocessor(DB.IFailuresPreprocessor)` vào `Transaction` chính.


22. **Ánh Xạ Phần Tử 2D (1-to-1 Correspondence) Trong `CopyElements`, Bảo Toàn Vị Trí `TextNote` & Chống Tráo Đổi Danh Tính Ghi Chú Khi Xoay View:**
    - *Hiện tượng:*
      1. Trong các mặt cắt chi tiết ngang (như `Section A`, `Section B` của cấu kiện cột/tường), khi copy các phần tử 2D (`DetailCurve`, `DB.FamilyInstance`, `DB.TextNote`, `DB.FilledRegion`) bằng `ElementTransformUtils.CopyElements`, các phần tử được dán vào view đích ban đầu có thể bị xoay góc do góc xoay của view đích trong hệ trục World.
      2. Nếu dùng thuật toán dò khoảng cách hình học (`_score` dựa trên `geo_dist = sqrt(s_rel_u - d_rel_u)**2 + ...`) **trước khi** các phần tử được xoay về góc chuẩn (`delta_ang`), tọa độ `d_uv` bị lệch $90^\circ$ so với `s_uv`. Vì tất cả các `TextNote` đều cùng class và cùng category, thuật toán chấm điểm hình học bị sai lệch hoàn toàn và tráo đổi chéo danh tính giữa các ghi chú: `'NF'` (Near Face) bị ghép với `'4/T70'` và văng ra ngoài mép trái; `'12N28 VERTICAL BARS'` bị ghép với `'NF'` và nhảy lên nằm đè vào chuỗi dim đỉnh; `'N12 TIES'` bị ghép với `'FF'` và tụt xuống cạnh đáy; còn `'4/T70'` bị ghép với `'12N28 VERTICAL BARS'` và rơi xuống góc dưới phải! Các đường chỉ dẫn (leader) bị trỏ ngược chiều hoặc sai vị trí.
      3. Khi gom cụm (`clusters`) các phần tử 2D nối liền nhau, nếu `DB.TextNote` không được đưa vào diện neo độc lập (`_is_solo_anchor`), nó có nguy cơ bị gom chung với các nét vẽ `DetailLine` lân cận và bị tính sai trọng tâm khung bao (bounding box).
    - *Khắc phục:*
      1. Khi số lượng phần tử trả về từ `ElementTransformUtils.CopyElements` trùng khớp với số lượng phần tử nguồn (`len(pasted_list) == len(ids_to_copy)`), Revit API đảm bảo thứ tự mảng danh sách được giữ nguyên vẹn 1-to-1. Do đó, **bắt buộc dùng ánh xạ trực tiếp `matched_src = {i: i}`**, triệt tiêu hoàn toàn rủi ro thuật toán chấm điểm hình học tráo nhầm đối tượng.
      2. Chỉ khi số lượng phần tử bị lệch (`len(pasted_list) != len(ids_to_copy)`), mới kích hoạt cơ chế fallback so khớp; và trong fallback, đối với `DB.TextNote`, **ưu tiên tuyệt đối so khớp theo chuỗi nội dung văn bản (`d_el.Text.strip() == s_el.Text.strip()`)** trước mọi tiêu chí khoảng cách tọa độ.
      3. Bổ sung `"is_text": isinstance(el, DB.TextNote)` vào `src_bounds` và khai báo trong `_is_solo_anchor` để bảo đảm mọi `DB.TextNote` luôn là một thực thể neo độc lập, tự do dịch chuyển theo đúng vùng neo 9-zone của chính nó và giữ nguyên vẹn các đường leader đi kèm.

23. **Sao Chép Cấu Kiện Phụ Kiện 3D (`WorkPlaneBased` / `FaceBased`) Giữa Các Assembly Xoay Góc Bất Kỳ (`GetTransform().BasisZ`):**
    - *Hiện tượng:*
      1. Trong mô hình Precast thực tế, các phụ kiện 3D (`Lifter`, `Grout Tube`, `Void Tube`, `Cast-in Plate`, `M20 Ferrule`, `Bracing Prop`) đều thuộc loại `FamilyPlacementType.WorkPlaneBased`, nhưng một số cấu kiện gắn trực tiếp lên mặt tường (`el.HostFace != None`), trong khi một số cấu kiện khác bị mất liên kết mặt chủ (`Host = <not associated>`, `el.HostFace == None`) hoặc đã từng bị đối xứng (`el.FacingFlipped == True` dù `el.CanFlipFacing == False`).
      2. Nếu dùng `ElementTransformUtils.CopyElements` rồi gọi `RotateElement` quanh trục `BasisZ` cho cấu kiện `WorkPlaneBased` có mặt phẳng làm việc thẳng đứng (`Normal = (±1, 0, 0)`), Revit sẽ từ chối hoặc bỏ qua phép xoay vì trục xoay không vuông góc với mặt phẳng làm việc của cấu kiện, dẫn đến sai lệch vị trí và hướng 3D khi copy sang tấm tường xoay $90^\circ$ / $180^\circ$.
      3. Nếu tính pháp tuyến mặt làm việc bằng tích có hướng $\vec{h}_s \times \vec{f}_s$ mà không xét trạng thái ma trận trái chiều khi `FacingFlipped ^ HandFlipped`, vector pháp tuyến sẽ bị ngược dấu làm cấu kiện lật vào trong hoặc nhảy sang mặt đối diện.
    - *Khắc phục:*
      1. Luôn trích xuất pháp tuyến mặt phẳng làm việc thực tế của cấu kiện nguồn từ trục $Z$ của ma trận biến đổi cục bộ: $\vec{n}_s = \text{el.GetTransform().BasisZ.Normalize()}$ (luôn chính xác tuyệt đối cho cả cấu kiện có `HostFace` lẫn cấu kiện `<not associated>` hoặc đã bị `Mirror`).
      2. Ánh xạ đồng thời tọa độ $(u, v, w)$, vector hướng $\vec{h}_s = \text{el.HandOrientation}$ và pháp tuyến $\vec{n}_s$ từ hệ trục 3D tấm nguồn $(\vec{w}_{x,s}, \vec{w}_{y,s}, \vec{w}_{z,s})$ sang hệ trục 3D tấm đích $(\vec{w}_{x,d}, \vec{w}_{y,d}, \vec{w}_{z,d})$.
      3. Dò tìm mặt `PlanarFace` (tường thẳng) hoặc `CylindricalFace` (tường cong `DB.Arc`, dùng `cf.Project(pt_d)` và `cf.ComputeNormal(ir.UVPoint)`) trên tấm tường/cột đích có $\vec{n}_f \cdot \vec{n}_{d,\text{target}} > 0.985$ và khoảng cách vuông góc $\le 5\text{ mm}$, đặt bằng `doc.Create.NewFamilyInstance(face.Reference, pt_proj, hand_d, el.Symbol)`. Riêng trên `CylindricalFace`, sau khi tạo cần kiểm tra góc lệch giữa `new_el.HandOrientation` và `hand_d` để xoay bù quanh trục pháp tuyến `Line.CreateUnbound(pt_proj, n_cf)`.
      4. Đối với các cấu kiện nằm lệch khỏi mặt tường (như Ferrule nằm trong hốc âm `TB1`, Lifter cạnh vát, hoặc có độ lệch `Offset` lớn trên tường cong) khiến `NewFamilyInstance` trên mặt tường không giữ được tọa độ $(x, y, z)$, tạo một mặt phẳng tham chiếu tạm thời `rp = doc.Create.NewReferencePlane(pt_d, pt_d + tangent, cut_vec, safe_view)` có pháp tuyến đúng bằng $\vec{n}_{d,\text{target}}$ đi qua đúng $P_d$, đặt cấu kiện lên `rp.GetReference()`, sau đó xóa ngay `doc.Delete(rp.Id)` trong cùng Transaction để giữ nguyên tuyệt đối tọa độ 3D (`PtErr = 0.0000 ft`) và góc xoay (`HandDot = 1.0`, `TrZDot = 1.0`). Luôn lọc bỏ các Family `IsInPlace == True` khi quét thành viên Assembly.

24. **Bắt Trực Tiếp Đỉnh Góc Tường 3D Cho Đường Dim Chéo (`edge.GetEndPointReference`) & Đồng Bộ `ViewName` Của Schedule:**
    - *Hiện tượng:*
      1. Trong Revit API, `doc.Create.NewDimension(view, d_line, ref_array)` không cho phép bắt Dim chéo (`DIAG`) vào mặt phẳng `PlanarFace.Reference` (`:SURFACE`) hay cạnh `Edge.Reference` (`:LINEAR`). Nếu lấy 2 tham chiếu đỉnh `edge.GetEndPointReference(0/1)` (`:LINEAR/0`, `:LINEAR/1`) nhưng tạo `d_line = Line.CreateBound(pt1_3d, pt2_3d)` từ tọa độ 3D thô của 2 đỉnh có độ sâu $d = \vec{P} \cdot \vec{V}_d$ chênh lệch nhau (hoặc sai số dấu phẩy động khi tường đặt nghiêng), Revit sẽ ném ngoại lệ `The direction of dimension is invalid` vì $\vec{d}_{\text{line}} \cdot \vec{V}_d \neq 0$.
      2. Khi tạo hàng loạt Schedule (`Part List`, `Wall Schedule`) bằng `AssemblyViewUtils.CreatePartList` / `CreateSingleCategorySchedule`, Revit tự động gắn hậu tố số tăng dần (`Part List1`, `Part List11`, `Wall Schedule10`) làm sai tiêu đề `Header(0, 0)` hiển thị trên Sheet đích.
    - *Khắc phục:*
      1. Quét `edge.GetEndPointReference(0)` và `edge.GetEndPointReference(1)` trên `Solid` của bức tường đích (`opts.ComputeReferences = True`, `opts.View = view_dst`) để lấy đúng 2 điểm góc 3D mặt trước tại $(u_1, v_1)$ và $(u_2, v_2)$, đồng thời **chiếu phẳng tuyệt đối** 2 đầu mút của `d_line` về đúng mặt phẳng `view_dst.Origin` ($\vec{P}_{\text{plane}} = u\vec{R} + v\vec{U} + d_0\vec{V}_d$) trước khi gọi `NewDimension`. Nhờ đó đường Dim chéo bám trực tiếp 100% vào góc tường 3D mà không cần tạo `DetailLine` 2D phụ trợ (chỉ fallback về `DetailCurve` ẩn khi góc tường bị vát cong/khoét lỗ không có đỉnh 3D).
      2. Khi đồng bộ Schedule trên Sheet (`_sync_sheet_schedules`), luôn tái sử dụng các Schedule chưa đặt lên Sheet của Assembly đích (`unplaced_asm_scheds_by_cat`), đồng bộ `sched_dst.Name` (`ViewName`), `VIEW_DESCRIPTION` và ô tiêu đề `Header(0, 0)` từ Schedule mẫu (tự động thay mã Assembly nguồn bằng mã Assembly đích hoặc xóa bỏ đuôi số tự tăng `1..11`).

25. **Phòng Chống Crash Revit Trên Cửa Sổ Modeless (`win.Show()`) Với `__persistentengine__ = True` (Auto Dim Pro):**
    - *Hiện tượng:*
      1. Khi mở cửa sổ WPF ở chế độ Modeless (`win.Show()`), các sự kiện click nút trên giao diện (như `btnScan` / `Scan View`) chạy trên luồng WPF UI bên ngoài `IExternalCommand.Execute` và `IExternalEventHandler.Execute`. Nếu gọi trực tiếp `FilteredElementCollector(doc)`, `wall.get_Geometry(opt)` (`ComputeReferences = True`) hoặc `HOST_APP.uiapp` trong hàm xử lý nút bấm Modeless sẽ gây xung đột bộ nhớ C++ (`AccessViolationException`) làm sập đứng Revit ngay lập tức.
      2. Khi bật `__persistentengine__ = True`, các biến toàn cục ở cấp module như `doc = revit.doc`, `uidoc = revit.uidoc` hoặc danh sách phần tử C++ (`vm.Elements`, `dim_types`, `spot_types`, `ext_handler.all_elements`) sẽ bị lưu giữ qua nhiều phiên làm việc. Khi người dùng đóng/mở file dự án mới hoặc Undo/Redo, việc truyền `doc` cũ vào `Reference.ParseFromStableRepresentation(doc, ...)` hoặc `with revit.Transaction(...)` sẽ truy cập con trỏ C++ đã bị hủy (`InvalidObjectException` / native crash).
      3. Khi tạo chuỗi `Dimension` ngang/đứng đi qua nhiều phụ kiện (như 2 ống Ferrule hoặc Lifter xếp chồng lên nhau có cùng tọa độ ngang $u$), nếu đưa cả 2 tham chiếu trùng tọa độ vào cùng một `ReferenceArray`, bộ giải kích thước C++ của Revit sẽ sinh đoạn dim $0\text{ mm}$ hoặc crash ngầm.
    - *Khắc phục:*
      1. **Tách bạch luồng UI và luồng Revit API:** Nút `btnScan` khi click từ cửa sổ Modeless chỉ được phép gán `self.ext_handler.action = "SCAN"` và gọi `self.ext_event.Raise()`, để toàn bộ quá trình quét hình học chạy an toàn bên trong `IExternalEventHandler.Execute(uiapp)` (riêng lần quét đầu tiên khi vừa mở tool trong `main()` thì gọi trực tiếp `win.execute_scan_in_api_context(doc, uidoc)` trước `win.Show()`). Khi đóng cửa sổ (`self.Closed`), chủ động gọi `self.ext_event.Dispose()` và đóng cửa sổ `_active_win` cũ trước khi mở cửa sổ mới.
      2. **Tuyệt đối không lưu `doc = revit.doc` ở cấp module và không giữ con trỏ `DB.Element` sống qua các frame Modeless:** Trong mọi hàm helper hình học (`get_horizontal_reference`, `get_vertical_reference`, `get_plate_boundary_refs`), luôn lấy `doc = instance.Document` trực tiếp từ phần tử; trong ViewModel và Handler chỉ lưu `ElementId.IntegerValue` (`self.ElementIds`, `self.dim_type_ids`, `self.spot_type_ids`, `self.all_element_ids`) và giải tham chiếu lại bằng `doc.GetElement(ElementId(int_id))` kèm kiểm tra `el.IsValidObject` ngay bên trong `Execute(uiapp)`.
      3. **Khử trùng lặp tọa độ tham chiếu (`build_deduped_ref_array`):** Trước khi gọi `doc.Create.NewDimension`, luôn lọc bỏ các tham chiếu phụ kiện có tọa độ chiếu dọc theo đường dim trùng nhau (hoặc trùng với 2 biên tường `min_h`/`max_h`, `min_v`/`max_v`) với ngưỡng `min_gap_ft = 0.01` ($\approx 3\text{ mm}$).

26. **Tọa Độ Gốc Của `DimensionSegment.TextPosition` Là Chân Đáy Chữ (Baseline), Không Phải Tâm Chữ:**
    - *Hiện tượng:* Khi muốn lật/đẩy số kích thước `DimensionSegment` xuống phía dưới đường Dim (Stagger Dimension), nếu chỉ lấy đối xứng gương `new_pos = seg.Origin - dir_up * (measured_d_up + extra)` dựa theo `measured_d_up = (seg.TextPosition - seg.Origin) · n`, thì chữ số mới chỉ tụt xuống chạm ngay đường Dim và toàn bộ thân chữ vẫn vươn ngược lên trên đường Dim, đè lên số liền kề.
    - *Nguyên nhân:* Trong Revit API, `seg.TextPosition` mặc định nằm tại điểm **đáy-giữa (Baseline)** cách đường Dim đúng bằng `TEXT_DIST_TO_LINE` (ví dụ `0.2 mm` trên giấy), còn phần thân chữ cao `TEXT_SIZE` (`2.5 mm`) luôn mọc **lên phía trên** từ `TextPosition`.
    - *Khắc phục:* Khi dịch chữ sang phía dưới đường Dim (ngược chiều `dir_up`), **bắt buộc cộng trọn vẹn 1 lần chiều cao chữ `TEXT_SIZE × view.Scale`** vào khoảng dịch:
      $$\vec{P}_{\text{new}} = \vec{P}_{\text{origin}} - \vec{n}_{\text{up}} \cdot \big(\text{TEXT\_SIZE} + \text{TEXT\_DIST\_TO\_LINE} + \Delta_{\text{extra}}\big) \times \text{view.Scale}$$
      Nhờ đó đỉnh trên của chữ nằm thoáng ngay dưới đường Dim (cách đường Dim đúng $\text{TEXT\_DIST\_TO\_LINE} + \Delta_{\text{extra}}$ trên giấy) ở mọi tỷ lệ `view.Scale`.

27. **Lỗi Xoay Ngang $90^\circ$ Khi `NewFamilyInstance` Trên `CylindricalFace` Với `refDir = +Z` & Hot-Reload WPF Pack URI (C# Revit Add-in):**
    - *Hiện tượng:*
      1. Khi đặt `FamilyInstance` (`WorkPlaneBased`) lên mặt tường cong thẳng đứng `DB.CylindricalFace` bằng `doc.Create.NewFamilyInstance(cylFaceRef, pt, XYZ.BasisZ, sym)` với `refDir = +Z` (trùng trục đứng của mặt trụ), Revit API 2024 tự động xoay `BasisX` lệch ngang $90^\circ$ theo phương tiếp tuyến ngang thay vì hướng `+Z`, khiến Grout Tube, Ferrule và Bracing nằm ngang dọc theo cung tường thay vì đứng thẳng. Ngoài ra, trên tường cong $R$, chiều dài cung thực tế thay đổi theo từng mặt Host ($L_{\text{face}} = R_{\text{face}} \cdot |\Delta\theta|$, vd: mặt lồi $3023.8\text{ mm}$, mặt lõm $2788.2\text{ mm}$, đáy rãnh Rebate $2819.6\text{ mm}$), không được dùng dây cung thẳng `P1 - P0`.
      2. Khi phát triển Revit C# WPF Add-in theo cơ chế Hot-Reload (nạp DLL mới có `-p:AssemblyName=Foo.Hot_<ts>` vào cùng phiên Revit đang mở), nếu chạy `dotnet build` ở chế độ incremental thông thường, MSBuild không sinh lại `*.g.cs` nên Pack URI vẫn giữ `/Foo;component/...`, khiến WPF nạp nhầm BAML giao diện XAML cũ đang nằm trong `AppDomain`.
    - *Khắc phục:*
      1. Sau khi đặt hàng loạt cấu kiện lên `CylindricalFace` và gọi 1 lần `doc.Regenerate()`, đo trực tiếp `tr = inst.GetTotalTransform()`, chiếu `desiredDir` lên mặt phẳng tiếp tuyến vuông góc với `tr.BasisZ`, tính góc lệch có dấu $\alpha = \operatorname{atan2}((\vec{b}_x \times \vec{d}_{\text{target}})\cdot\vec{b}_z,\; \vec{b}_x \cdot \vec{d}_{\text{target}})$ rồi gọi `ElementTransformUtils.RotateElement(doc, inst.Id, Line.CreateBound(pt, pt + tr.BasisZ), alpha)` để ép `BasisX` về chuẩn $0.00^\circ$.
      2. Luôn thêm cờ `--no-incremental` khi build DLL Hot-Reload (và khi build lại bản chuẩn) để `MarkupCompilePass1` sinh lại toàn bộ Pack URI khớp chính xác tên `AssemblyName` mới.

28. **Phân Giải Tham Chiếu Dim Bất Biến Góc Xoay (`90°` Ferrule) & Bẫy `SilentFailuresPreprocessor` Xóa Tham Chiếu Lúc `Transaction.Commit()`:**
    - *Hiện tượng:*
      1. Khi nhân bản Dimension từ tấm tường mẫu (`L2P018`) sang các tấm đích (`L2P003`, `L2P010`, `L2P024`), cùng một Family phụ kiện (như `HPCE_M20_Ferrule`) có thể bị đặt **xoay $90^\circ$** trong mặt phẳng tường giữa tấm mẫu (`BasisX // vu, BasisY // vr`) và tấm đích (`BasisX // vr, BasisY // vu`). Nếu tái sử dụng mù `StableSuffix` (vd: `12:LINEAR` cho Dim ngang hoặc `1:SURFACE` cho Dim đứng), tham chiếu đích bị xoay vuông góc với trục đo.
      2. Ngay bên trong `SubTransaction`, `doc.Create.NewDimension` + `doc.Regenerate()` có thể chưa xóa tham chiếu sai; nhưng đến lúc **`tx.Commit()`**, Revit kích hoạt Failure *"One or more dimension references are or have become invalid"* và `SilentFailuresPreprocessor` gọi `ResolveFailure` khiến Revit **âm thầm xóa sạch toàn bộ 16–18 tham chiếu Ferrule**, làm chuỗi Dim sụp về 1 đoạn tổng duy nhất (`[6180]`, `[7160]`, `[5126]`).
      3. Tương tự, trên mặt cắt ngang nhìn từ trên xuống (`Section A`, `ViewDirection = (0, 0, -1)`), trục đứng `V` đo **bề dày tường** đến tâm ống (`[100, 100]`) chứ không phải chiều cao đứng của ống (`700/800`); nếu áp dụng luật ưu tiên mặt cực trị đầu ống (`GetInstanceExtremeGeomRef`) cho `Grout Tube`/`Void Tube` mà không khóa điều kiện mặt đứng (`Math.Abs(view.ViewDirection.Z) < 0.85`), Dim bề dày trên `Section A` sẽ bị lệch thành `[200, 0]`.
    - *Khắc phục:*
      1. **Lưu & đối chiếu hệ trục `GetTransform()` (`SrcAbsDotX`, `SrcAbsDotY`) với `measureVec`:** Trước khi dùng `StableSuffix`, kiểm tra độ lệch góc xoay giữa `srcFi` và `dstFi` và xác thực hướng thực tế của `Reference` (`CenterLeftRight` $\leftrightarrow |\vec{b}_x \cdot \vec{m}| \ge 0.90$, `CenterFrontBack` $\leftrightarrow |\vec{b}_y \cdot \vec{m}| \ge 0.90$, `CenterElevation` $\leftrightarrow |\vec{b}_z \cdot \vec{m}| \ge 0.90$, hoặc kiểm tra `PlanarFace.FaceNormal` / `Line.Direction` qua `GetGeometryObjectFromReference`). Khi lệch góc xoay, tự động chọn trực tiếp `FamilyInstanceReferenceType` có pháp tuyến song song `measureVec`.
      2. **Mở rộng `ExpandFullBand` cho phụ kiện đa tham chiếu (`CP1` có 2 mặt trên/dưới) + khóa vùng mép (`EdgeSideGuard`):** Luôn quét đủ toàn bộ phụ kiện cùng dải khi mẫu dim hết dải (tránh gộp nhầm 2 spec vào cùng 1 tấm khi cao độ dịch chuyển), kèm guard cùng phía trái/phải cho Dim đơn lẻ (`|candUNorm - specUNorm| <= 0.30`) để tấm vát 1 bên (`L2P024`) không bắn Dim xuyên tường.
      3. **Khóa điều kiện `isElevationView` (`|ViewDirection.Z| < 0.85`)** khi ưu tiên mặt cực trị đầu ống cho `Grout Tube`/`Void Tube` (tránh `[0]` khi ống lật ngược trên `PLAN` mà vẫn giữ chuẩn `[100, 100]` trên `Section A`), đồng thời chặn mọi `DimensionSegment` có giá trị `0` (`< 0.005 ft`) trong `TryCreateDimInSubTx`.
