# 003 — Chuyển đổi `Precast Model` từ pyRevit Python sang C# Revit Add-in

| Trường | Giá trị |
| :--- | :--- |
| Trạng thái | **APPROVED — đang triển khai (Tầng 5)** |
| Chủ trì | Gemini |
| Nhánh | `gemini/precast-model-csharp` |
| Ngày | 2026-12-30 |
| Nguồn đối chiếu | `HT Tool.extension\HT Tool.Tab\Precast Model.panel\Precast Model.pushbutton` |

---

## I. Ràng buộc (Tầng 1)

1. Giữ nguyên bản Python gốc trong `HT Tool.extension`; tạo Add-in C# độc lập tại `RevitAddins/HT.PrecastModel/`.
2. Tuân thủ `GEMINI.md` Mục II: chiếu vuông góc `ProjectPointOnFace`, vòng lặp `while (true)` cho `Apply & Select Next`, parameter fallback (`X dimenstion`, `X_Dimension`, `X dimension`), `doc.Regenerate()` trước `Commit()`, `uidoc.RefreshActiveView()` sau `Commit()`.
3. Tương thích 100% file cấu hình `%APPDATA%\HT_Tool\Precast_Model.json`.
4. Giữ nguyên quy ước rải đối xứng `± i * Space` tính từ tâm CG cho `Top Lifter`, `Edge Lifter`, `Bracing`.

---

## II. Đặc tả Chức năng (Tầng 2)

6 nhóm cấu kiện đặt trên tường Precast (`LocationCurve`):
1. **Grout Tube:** đáy tường (`bottom_z + offsetZ`), hướng lên (`+Z` hoặc `dir`), chế độ đối xứng hoặc chia đều `Edge L/R`, đặt `X dimenstion = wallWidth / 2`.
2. **Void Tube:** đỉnh tường (`top_z + offsetZ`), hướng xuống (`-Z` hoặc `dir`), chế độ đối xứng hoặc chia đều `Edge L/R`, đặt `X dimenstion = wallWidth / 2`.
3. **Top Lifter:** đỉnh tường (`top_z + offsetZ`), mặc định `Qty = 2, Space = ceil(L/4, 100)` hoặc custom `Qty & Space`, đặt `X dimenstion = wallWidth / 2`.
4. **Edge Lifter:** cạnh Left/Right/Both, mặc định `Qty = 2, Space = floor(H/4, 100)` hoặc custom `Qty & Space`, đặt `X dimenstion = wallWidth / 2`.
5. **Ferrule:** theo cao độ tâm `Recess` (tùy chọn), rải từ `Start` đến `L - End` theo bước `Spacing`, luôn thêm điểm cuối `L - End`.
6. **Bracing:** luôn host trên `Interior Face`, cao độ mặc định `ceil(3/5 * H, 100)` hoặc custom `Height Z`, rải mặc định `Qty = 2, Space = ceil(L/4, 100)` hoặc custom `Qty & Space`, gán tham số `Prop Height`.

---

## III. Kiến trúc & Thuật toán (Tầng 3)

- **Solution:** `RevitAddins/HT.PrecastModel/HT.PrecastModel.sln`
  - `src/HT.PrecastModel`: target `net48` (Revit 2024), `UseWPF=true`, sẵn cấu trúc mở rộng `net8.0-windows` (Revit 2025+).
  - `tests/HT.PrecastModel.Tests`: `net8.0` xUnit kiểm thử toàn bộ lớp `Core`.
- **Single Source of Truth:** `PrecastCalculator.ComputePlan(WallMetrics, PrecastSettings)` trả về `PlacementPlan` dùng chung cho cả `PreviewCanvasRenderer` (2D WPF) và `PrecastPlacementService` (3D Revit API).
- **Ribbon:** Tab `HT Tool C#` → Panel `Precast Model` → nút `Precast Model`.

---

## IV. Danh sách Task & Tiêu chí Nghiệm thu (Tầng 4)

1. Thiết lập nhánh, spec, claim file, cài `.NET 8 SDK`.
2. Khởi tạo Solution & 2 project + copy tài nguyên (`icon.png`, `config.default.json`).
3. Triển khai Core Engine (`PrecastSettings`, `WallMetrics`, `PlacementPlan`, `PrecastCalculator`, `ConfigStorage`) + Unit Tests.
4. Triển khai Revit API layer (`SelectionFilters`, `FamilyCatalogService`, `GeometryHelper`, `PrecastPlacementService`).
5. Triển khai WPF UI (`PrecastModelWindow.xaml/.cs`) & `PreviewCanvasRenderer`.
6. Triển khai `App.cs`, `PrecastModelCommand.cs`, `.addin` manifest, `scripts/install_revit2024.ps1`.
7. Build Release, chạy `dotnet test`, cài đặt & kiểm chứng thực tế trên Revit 2024.
8. Viết handoff & cập nhật `docs/COORDINATION.md`.
