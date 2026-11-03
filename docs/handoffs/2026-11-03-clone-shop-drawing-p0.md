# Handoff — Clone Shop Drawing: 5 lỗi P0 cần xử lý

| Trường | Giá trị |
| :--- | :--- |
| Ngày | 2026-11-03 |
| Người review | OpenCode (chỉ đọc, không sửa tool) |
| Người thực thi đề xuất | Gemini |
| Tool | `Z:\PROJECTS\HPCE\0001-REVIT FAMILY\pyHD\HT Tool.extension\HT Tool.Tab\Precast.panel\Clone Shop Drawing.pushbutton` |
| File phân tích | `script.py` (3.429 dòng), `ui.xaml` (192 dòng), `bundle.yaml` |
| Trạng thái | 📋 proposal — **chưa sửa dòng code nào** |
| Cổng chặn | Chưa được viết code cho đến khi người dùng duyệt Plan + Task List (Tầng 4, `GEMINI.md`) |

---

## 1. Task

Sửa 5 lỗi có thể gây **mất dữ liệu**, **sai bản vẽ** hoặc **báo thành công giả** trong tool
Clone Shop Drawing. Đây là các lỗi phát hiện bằng đọc mã tĩnh, đã đối chiếu với
`RevitAPI.xml` của Revit 2024/2025/2026.

Thứ tự ưu tiên (không đảo):

| # | Lỗi | Mức | Hậu quả |
| :--- | :--- | :--- | :--- |
| P0-1 | `clean_existing` mặc định bật + lỗi bị nuốt + vẫn commit | 🔴 | View trắng, báo "Thành công" |
| P0-2 | Tự xóa view "orphan" của assembly đích | 🔴 | Mất view đang làm dở |
| P0-3 | 2 instance cùng Assembly Type bị gộp vào 1 sheet | 🔴 | Trộn 2 panel, ghi đè panel 1 |
| P0-4 | Giả định thứ tự trả về của `CopyElements` | 🔴 | Dim/2D xoay và di chuyển sai element |
| P0-5 | `VIEW_DESCRIPTION` copy nguyên văn + `filtered_targets` | 🟠 | Sai tên panel; target tick bị bỏ qua |

**Ngoài phạm vi handoff này:** các lỗi P1/P2 liệt kê ở Mục 5. Không gộp vào cùng PR để
giữ thay đổi nhỏ và kiểm chứng được.

---

## 2. File đã sửa

**Không sửa file nào trong tool Revit.**

File duy nhất được tạo:

- `docs/handoffs/2026-11-03-clone-shop-drawing-p0.md` (file này)

Không có thay đổi trong `Z:\...\Clone Shop Drawing.pushbutton\`.
Không có thay đổi trong repo `D:\PhânTích& Update` ngoài file handoff.

> Trước khi Gemini sửa: tạo một bản snapshot của thư mục tool (zip có timestamp) vì
> source trên `Z:` không nằm trong git của repo này, không có baseline để revert.

---

## 3. Quyết định & lý do

### 3.1 Vì sao P0-1 là lỗi nặng nhất

Chuỗi thực thi hiện tại:

1. `ui.xaml:165` — `chkCleanExisting` có `IsChecked="True"`.
2. `script.py:3768` — đọc thành `clean_existing`.
3. `script.py:3417-3425` — gọi `clean_target_view_annotations`.
4. `script.py:3070-3139` — xóa Dim, Spot, Tag, TextNote, DetailCurve, FilledRegion,
   DetailComponent và Detail Group trong view đích.
5. Nếu clone 2D lỗi: `script.py:2317-2320` bắt `Exception`, rollback SubTransaction
   của riêng 2D, **trả về 0** — không ném lỗi ra ngoài.
6. Nếu từng dimension lỗi: mỗi dimension có SubTransaction riêng và nuốt lỗi
   (`script.py:1497-1520`, tương tự cho spot/tag).
7. `script.py:3830-3831` — transaction ngoài vẫn `Commit()`.
8. `script.py:3837-3854` — hộp thoại luôn hiện **"Clone Shop Drawing Thành Công"**,
   chỉ hiển thị số lượng tạo được, không có số lượng thất bại.

Kết quả: mất chú thích nhưng người dùng nhận thông báo thành công. Đây là lỗi duy nhất
trong danh sách vừa gây mất dữ liệu vừa che giấu hậu quả.

**Quyết định:** mặc định tắt xóa; khi bật phải xác nhận 2 lớp; mỗi view phải là một đơn
vị rollback độc lập; báo cáo cuối phải có số fail và lý do.

### 3.2 Vì sao P0-2 nguy hiểm

`script.py:2951-2965`: khi assembly đích chưa có sheet (hoặc sheet 0 viewport), tool quét
toàn bộ `DB.View` gắn với assembly, bỏ qua view đang active, rồi `doc.Delete(...)`.

View đó có thể là Section/Callout người dùng vừa tạo nhưng chưa kéo lên sheet. Không có
xác nhận, không log, không phân biệt view do tool tạo hay người dùng tạo.

**Quyết định:** bỏ hành vi xóa ở P0. Nếu cần dọn, làm thành tính năng riêng, chỉ xóa view
do tool tạo (đánh dấu bằng ExtensibleStorage hoặc shared parameter nội bộ), và luôn liệt kê
tên view trước khi xóa.

### 3.3 Vì sao P0-3 là lỗi đúng/sai

Điều kiện kích hoạt: người dùng preselect ≥ 2 instance cùng Assembly Type trong Revit
trước khi mở tool (tool chỉ hiện 1 đại diện mỗi type — `script.py:3542-3544`).

Với instance thứ 2:

- `find_existing_sheet_for_assembly` kiểm tra theo thứ tự: param assembly của sheet →
  **`SheetNumber == tên Assembly Type`** (`script.py:2872`) → param assembly của viewport.
- Vì 2 instance cùng type, `SheetNumber` trùng → trả về sheet của instance 1.
- `create_or_sync_assembly_sheet_from_template` thấy sheet đã có viewport → gọi
  `pair_and_sync_sheet_views(..., target_asm=instance_2)` (`script.py:2932-2936`).
- View của instance 1 bị pair với template và bị clone đè.
- Nếu thiếu view, tool tạo view cho instance 2 rồi đặt lên sheet của instance 1
  (`script.py:3284-3311`).

Kết quả: một sheet trộn 2 panel; panel 1 bị ghi đè; panel 2 không có sheet riêng.

**Quyết định:** khi đang ở Assembly mode, chỉ chấp nhận sheet khớp **Assembly Instance ID**.
Bỏ fallback `SheetNumber` nếu sheet đó đã gắn với một assembly instance khác. Đồng thời
cảnh báo khi còn N instance cùng type chưa có sheet.

### 3.4 Vì sao P0-4 là lỗi âm thầm

`script.py:2194-2201`:

```python
pasted_ids = DB.ElementTransformUtils.CopyElements(...)
pasted_list = list(pasted_ids)
```

Sau đó code dùng `pasted_list[idx]` theo đúng index của `ids_to_copy` để:

- phát hiện và bù góc xoay (`script.py:2205-2225`),
- đọc bounds đích (`script.py:2229-2235`),
- gom cụm và di chuyển 2D (`script.py:2238-2313`).

`RevitAPI.xml` chỉ ghi: *"The ids of the newly created copied elements."* — **không cam kết
thứ tự**. Nếu Revit trả khác thứ tự, tool xoay/di chuyển sai element, không ném lỗi, và
số liệu trong hộp thoại vẫn báo thành công.

**Quyết định:** không dựa vào index. Tối thiểu phải thêm guard và kiểm tra chéo; tốt hơn là
map element nguồn → đích bằng (`ViewType`, loại element, bounding box tương đối) trước khi
xoay/di chuyển. Nếu không map được thì bỏ qua phần tử đó và ghi vào báo cáo, tuyệt đối không
đoán.

### 3.5 Vì sao P0-5 tách làm 2 việc nhỏ

- `VIEW_DESCRIPTION` (`script.py:2663-2672`) copy nguyên chuỗi. Với shop drawing precast,
  tiêu đề view ghi sai mã panel là lỗi QA có thể dẫn đến fabricate sai.
- `filtered_targets` (`script.py:3757`) chỉ lấy target đang hiển thị sau search. Target đã
  tick nhưng bị search ẩn sẽ không được chạy, không cảnh báo. Nhãn "Đã chọn"
  (`script.py:3652-3654`) cũng chỉ đếm trong danh sách lọc và không cập nhật khi tick
  từng item.

Hai lỗi này độc lập, sửa nhỏ, không rủi ro cấu trúc — gộp vào cùng đợt P0 để người dùng
không phải chạy lại quy trình kiểm thử hai lần.

---

## 4. Bằng chứng

### 4.1 Đọc mã tĩnh

Đã đọc toàn bộ `script.py` (3.429 dòng) và `ui.xaml` (192 dòng). Các số dòng ở trên là
theo file hiện tại, `LastWriteTime` 2026-10-30 16:54.

Các điểm đã đối chiếu chéo:

- `_on_run_clicked` → `clone_single_view_pair` → 5 engine: khớp luồng ở Mục 3.1.
- `clean_target_view_annotations`: cờ xóa gắn với cờ clone (`clean_dims=clone_dims`…),
  nên không có chuyện xóa category không được clone. Đây là điểm thiết kế tốt, giữ nguyên.
- `clone_2d_elements_with_9zone_anchor`: bỏ qua member của Group
  (`script.py:2092-2098`) nhưng engine Dim/Tag không bỏ qua → cần test nhân đôi (Mục 5).

### 4.2 Đối chiếu Revit API

| API | Kết luận | Nguồn |
| :--- | :--- | :--- |
| `View.ViewDirection` | "direction towards the viewer" → mapping `Z<0 → ElevationBottom`, `Z>0 → HorizontalDetail` là **đúng** | `RevitAPI.xml` 2024 |
| `Wall.Orientation` | "normal vector projected from the exterior side" → mặc định `wy = -n0` là phía trong, không phải AS-CAST | `RevitAPI.xml` 2024 |
| `ElementTransformUtils.CopyElements` | Chỉ trả về IDs, không cam kết thứ tự | `RevitAPI.xml` 2024 |
| `Viewport.SetBoxCenter` | Tâm hộp viewport, không gồm label → dùng đúng | `RevitAPI.xml` 2024 |

### 4.3 Chưa có bằng chứng runtime

Chưa chạy tool trong Revit (không có phiên Revit trong môi trường này). Vì vậy:

- Các lỗi P0-1, P0-2, P0-3, P0-5 là **suy luận trực tiếp từ luồng mã**, xác suất cao.
- P0-4 là **rủi ro theo tài liệu API**, chưa xác định được tần suất thực tế.
- Cần test matrix ở Mục 6 để chuyển từ "phân tích" sang "đã tái hiện".

---

## 5. Vấn đề mở

### 5.1 P1 nên sửa ngay sau P0

| # | Vấn đề | Dòng | Ghi chú |
| :--- | :--- | :--- | :--- |
| P1-1 | Wall chuẩn không nhất quán: `walls_in_view[0]` vs wall dài nhất | 512 / 2360 | Assembly nhiều wall → neo 2D và frame lệch nhau |
| P1-2 | AS-CAST heuristic có thể lật 180° | 2387-2415 | Panel trơn / tên family lạ → view nhìn mặt sau |
| P1-3 | Spot Elevations chỉ đặt được 4 góc | 1672-1677 | Nhiều BOP/TOP dọc mép sẽ chồng nhau |
| P1-4 | Tag chọn instance theo family + vị trí gần nhất | 1847-1850 | 4 corbel giống nhau → gắn nhầm |
| P1-5 | Schedule map theo `CategoryId` | 2791-2796 | 2 schedule cùng category đè nhau; multi-category đều là `-1` |
| P1-6 | Titleblock copy mọi parameter ghi được trừ 4 tên | 2755-2773 | Dán ngày/người thiết kế/dự án của mẫu lên mọi sheet |
| P1-7 | Dim/Tag trong Detail Group có thể bị nhân đôi | 2085-2098 | Cần test trước khi sửa |
| P1-8 | Sheet mẫu không thuộc assembly → view mới luôn `ElevationFront` | 2593-2608 | `f_src=None` → không xoay theo template |
| P1-9 | View 3D không đồng bộ hướng | 2675 | `ThreeD` bị loại khỏi align |
| P1-10 | 2D family bbox dùng world-aligned box | 424-476 | Panel xoay/angled → bounds phình, sub-role sai |

### 5.2 Hiệu năng / vận hành

- `_collect_project_data` gọi `find_existing_sheet_for_assembly` cho từng assembly
  (`script.py:3547`), mỗi lần quét toàn bộ sheet + viewport → O(A×S×V) ngay khi mở dialog.
- Blueprint nguồn được extract lại cho từng target, không cache.
- Clustering 2D O(n²) mỗi view.
- Không progress bar, không Cancel, không log file. `script.get_logger` được import
  (`script.py:31`) nhưng không dùng.

### 5.3 Điều chưa chắc chắn

- Thứ tự `CopyElements` trên thực tế có bị đảo không, và đảo trong điều kiện nào
  (group, view-specific family, nhiều loại element trộn lẫn).
- FilteredElementCollector của view có trả member nằm trong Detail Group không. Nếu có,
  P1-7 là lỗi thật; nếu không, chỉ là rủi ro lý thuyết.
- Hành vi `_find_viewer_element_for_view` với hack `view.Id - 1` trên Revit 2025/2026.
- Tần suất AS-CAST heuristic sai trên bộ panel thực tế của HPCE.

---

## 6. Việc tiếp theo

### 6.1 Trình tự thực thi đề xuất

1. **Snapshot** thư mục tool trước khi sửa.
2. **P0-1**: tắt mặc định `chkCleanExisting`; thêm xác nhận hiển thị số Dim/Spot/Tag/2D sẽ xóa.
3. **P0-2**: bỏ block `doc.Delete(orphan_vids)`; ghi chú lại thành feature riêng.
4. **P0-3**: chỉ match sheet theo Assembly Instance ID; cảnh báo instance cùng type.
5. **P0-5a**: thay tên assembly mẫu trong `VIEW_DESCRIPTION`.
6. **P0-5b**: `_on_run_clicked` lấy từ pool đầy đủ, không lấy `filtered_targets`.
7. **P0-4**: thêm guard/mapping cho `CopyElements` (làm sau cùng vì chạm engine 2D).
8. **P0-1b**: per-view SubTransaction + báo cáo fail/lý do ở hộp thoại cuối.

### 6.2 Tiêu chí nghiệm thu

| # | Tiêu chí | Cách kiểm |
| :--- | :--- | :--- |
| AC-1 | Mặc định không xóa; muốn xóa phải qua 2 lớp xác nhận và thấy số lượng | Mở tool, kiểm tra checkbox; bật lên, đọc hộp thoại xác nhận |
| AC-2 | Không còn `doc.Delete` view người dùng trong Assembly mode | Tạo 1 section chưa đặt sheet, chạy tool, section còn nguyên |
| AC-3 | 2 instance cùng type không ghi vào cùng sheet | Test T4, kiểm tra SheetNumber + assembly param của từng sheet |
| AC-4 | View đích fail thì rollback đúng view đó, không mất chú thích cũ | Test T6 + tiêm lỗi vào engine 2D |
| AC-5 | Hộp thoại cuối có "x thành công / y thất bại" và lý do | Chạy test có ít nhất 1 view fail |
| AC-6 | `Title on Sheet` của panel đích không còn tên panel mẫu | Test T1–T3, đọc parameter `VIEW_DESCRIPTION` |
| AC-7 | Tick target rồi search từ khóa khác vẫn clone đúng target đã tick | Test UI: tick A, search B, Run → A được chạy |

### 6.3 Test matrix tối thiểu (Revit 2024 + 2025)

| ID | Kịch bản | Trọng tâm |
| :--- | :--- | :--- |
| T1 | Panel trơn, 1 wall, 1 sheet mẫu chuẩn | Đường cơ sở |
| T2 | Panel có corbel + chamfer + recess | AS-CAST, tag, spot |
| T3 | Panel xoay 90° trong model | Wall frame, 9-zone, rotation |
| T4 | 2 instance cùng Assembly Type, preselect cả 2 | P0-3 |
| T5 | Sheet mẫu không gắn assembly (view tự do) | P1-8 |
| T6 | View đích đã có Dim/Tag/2D, bật clean | P0-1 |
| T7 | Template có Detail Group chứa Dim + Tag | P1-7 |
| T8 | Central model, có element chưa borrow | Transaction/worksharing |

Với mỗi test: chụp trước/sau, ghi số Dim/Spot/Tag/2D, kiểm tra SheetNumber, `VIEW_DESCRIPTION`,
và xác nhận không có element trùng ID.

### 6.4 Việc của OpenCode sau khi Gemini sửa

- Đọc lại diff, đối chiếu 5 mục P0.
- Chạy lại test matrix nếu có bản Revit.
- Cập nhật `docs/COORDINATION.md` mục "Xung đột đã biết" nếu phát sinh.

---

## Phụ lục A — Gợi ý kỹ thuật cho từng P0

> Chỉ là gợi ý, Gemini toàn quyền chọn cách triển khai miễn đạt AC.

### A.1 P0-1 — Clean an toàn

- Đổi `ui.xaml`: `chkCleanExisting IsChecked="False"`.
- Trước khi mở transaction, đếm phần tử sẽ xóa bằng collector read-only; hiển thị
  `TaskDialog` với số Dim/Spot/Tag/Text/Curve/Region/Group.
- Nếu người dùng đồng ý, mới chạy clean trong transaction.
- Giữ nguyên logic "cờ xóa gắn với cờ clone" — đây là điểm tốt.

### A.2 P0-1b — Rollback theo view + báo cáo

- Bọc `clean + 5 engine` của `clone_single_view_pair` trong **một SubTransaction**.
- Trả về `{"dims":…, "errors":[…], "status":"ok|partial|failed"}`.
- Nếu bất kỳ engine chính fail và `clean_existing=True` → rollback SubTransaction của view
  đó (giữ nguyên trạng thái trước khi chạy), ghi lỗi.
- Hộp thoại cuối: tổng hợp theo view, liệt kê view fail + exception message (rút gọn).
- Không nuốt exception ở mức engine nữa; chỉ nuốt ở mức "một phần tử" và phải đếm.

### A.3 P0-2 — Bỏ xóa orphan

- Xóa block `script.py:2951-2965`.
- Nếu vẫn muốn dọn: thêm checkbox "Dọn view mồ côi do tool tạo" mặc định tắt; chỉ xóa view
  có marker do tool ghi (ExtensibleStorage schema riêng), và liệt kê tên trước khi xóa.

### A.4 P0-3 — Match sheet theo instance

- Trong `find_existing_sheet_for_assembly`, khi có `asm` cụ thể:
  - Ưu tiên tuyệt đối param `VIEW_ASSOCIATED_ASSEMBLY_INSTANCE_ID` của sheet.
  - Sau đó param của viewport.
  - **Bỏ** nhánh `SheetNumber == asm_name` nếu sheet đã gắn với assembly khác.
- Thêm cảnh báo ở UI khi có >1 instance cùng type: "Còn N instance cùng type chưa có sheet;
  preselect từng instance nếu cần bản vẽ riêng."

### A.5 P0-4 — Không dựa vào index

- Cách rẻ nhất: sau `CopyElements`, kiểm tra `len(pasted_list) == len(ids_to_copy)`;
  nếu khác → rollback 2D và ghi lỗi, không đoán.
- Cách đúng: map theo `(element class, category, kích thước tương đối, vị trí chuẩn hóa)`
  giữa nguồn và đích; dùng map đó cho rotation/move.
- Tối thiểu: chỉ bù xoay khi element tham chiếu tìm được đúng là `DB.Line` / `DB.Group`
  chứa line, và log khi fallback.

### A.6 P0-5a — `VIEW_DESCRIPTION`

- Nếu `src_asm_name` khác rỗng và có trong `desc_val` → thay bằng `dst_asm_name`.
- Nếu `desc_val` rỗng → để trống, không copy tên mẫu.
- Thêm test T1–T3 kiểm tra parameter này.

### A.7 P0-5b — Target đã tick

- `_on_run_clicked`: lấy từ pool đầy đủ (`self.all_assemblies` / `self.all_sheets` /
  `self.all_views`) thay vì `self.filtered_targets`.
- `_update_target_count`: đếm trên pool đầy đủ; cập nhật khi checkbox đổi trạng thái
  (nếu pyRevit binding không bắn event, cập nhật ở `_refresh_target_list`,
  `_on_select_all_clicked`, `_on_select_none_clicked`, và hiển thị lại số đúng ở hộp thoại
  xác nhận trước khi chạy).
