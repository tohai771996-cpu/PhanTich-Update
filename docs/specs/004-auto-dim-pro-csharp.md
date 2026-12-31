# 004 — Tích hợp `Auto Dim Pro` (C# Native, Interactive 2D CAD Live View) & Đa phiên bản Revit 2024/2025/2026

| Trường | Giá trị |
| :--- | :--- |
| Trạng thái | **APPROVED — Đang triển khai (Tầng 5)** |
| Chủ trì | Gemini |
| Nhánh | `gemini/precast-model-csharp` |
| Ngày | 2026-12-31 |
| Nguồn đối chiếu | `C:\HPCE\Tools\pyrevit\HPCE SD.extension\HPCE SD.tab\06_Dim.panel\Auto Dim Pro.pushbutton` |

---

## I. Ràng buộc (Tầng 1)
1. Gộp chung thành 1 Solution/DLL duy nhất trong `RevitAddins/HT.PrecastModel/` (`HT.PrecastModel.dll`), giữ nguyên 100% tương thích với `PrecastModelCommand` và Hot-Reload hiện có.
2. Hỗ trợ đa phiên bản **Revit 2024 (`net48`)** + **Revit 2025 / 2026 (`net8.0-windows`)** dùng chung `ElementId.Value` (Int64) và conditional `TargetFramework` theo `$(RevitVersion)`.
3. Chạy Modeless bằng `IExternalEventHandler` — tuyệt đối không lưu con trỏ `Element` C++ qua các frame modeless (chỉ lưu `long ElementId.Value`).
4. Tuân thủ `GEMINI.md`: lọc bỏ Family `VOID` cắt lỗ nhưng giữ `Void Tube` (Lesson 11), `resolve_wall_corner_endpoint_ref` với fallback `DetailCurve` ẩn cho Diagonal Dim (Lesson 24), `doc.Regenerate()` trước `Commit()` và `uidoc.RefreshActiveView()` sau `Commit()` (Lesson 7), cấu hình lưu riêng tại `%APPDATA%\HT_Tool\AutoDimPro.json`.

## II. Đặc tả Chức năng (Tầng 2)
1. **Nhận diện View tự động:** hoạt động trực tiếp trên Assembly Elevation/Detail/Section View hoặc trên `ViewSheet` (tự tìm View mặt đứng chính `PLAN AS CAST` / `PLAN - ...`, bỏ qua `REO`).
2. **Đầy đủ 7 nhóm Dim chuẩn Precast + Openings + Overall + Diagonal + Spot Elevation:**
   - **Wall Openings:** chuỗi ngang & đứng qua tâm từng lỗ mở.
   - **Void Tubes:** chuỗi ngang trên đỉnh (`Top Offset`) + chiều cao ống ở Left Layer 2 (`left + 1*spacing`).
   - **Grout Tubes:** chuỗi ngang dưới đáy (`Bottom Offset`) + chiều cao ống (bỏ qua thép chờ dowel dài hơn) ở Left Layer 2.
   - **Bracing Ferrules:** chuỗi ngang nội bộ (`avg_v - 350 mm`) + chiều cao từ đáy ở Left Layer 4 (`left + 3*spacing`).
   - **Standard Ferrules:** chuỗi ngang nội bộ (`avg_v + 600 mm`) qua tham chiếu đứng hình học.
   - **Lifters:** Top Lifters ngang tại `top + spacing`; Side Lifters đứng Left Layer 3 (`left + 2*spacing`) & Right Layer 2 (`left + 1*spacing`).
   - **Cast-in Plates:** chuỗi đứng liên tục Left Layer 1 & Right Layer 1 (`top → plate top/bot → bottom`) + chuỗi ngang cho tấm trên cùng Left & Right.
   - **Generic Family Fallback:** chuỗi ngang trên đỉnh.
   - **Wall Overall (Width & Height):** `top + 2*spacing` & Left Layer 5 (`left + 4*spacing`), ưu tiên style `4.0 ARIAL NARROW`.
   - **Spot Elevations:** Top (`1. TOP - SD`) & Bottom (`1. BOP - SD`) ở Left Layer 6 (`left + 6*spacing`).
   - **Diagonal Dimension:** Tier 1 dùng `edge.GetEndPointReference` 2 góc tường đối diện; Tier 2 fallback 2 `DetailCurve` ẩn dài `0.02 ft`.
3. **Interactive 2D CAD Live View (C# WPF 60fps):**
   - Zoom theo con trỏ chuột (Wheel), Pan (kéo chuột), Double-click / nút `Fit`.
   - Nút chuyển chủ đề `Light CAD Sheet` (nền giấy trắng) ⇄ `Dark Blueprint` (nền xanh đậm).
   - Hover highlight & tooltip inspect chi tiết từng chuỗi Dim / cấu kiện.
   - Gạch chéo 45°, đường gióng nét đứt, nhãn kích thước nền halo, cảnh báo đè chữ / đoạn ngắn, hiển thị tổng số chuỗi Dim.
   - Tùy chọn **Auto-Scan khi đổi View** (`UIApplication.ViewActivated`) + thanh lọc tìm Family + nút **Undo Last Run**.

## III. Kiến trúc Module mới trong `HT.PrecastModel`
- `AutoDim/Core/Models/`: `AutoDimModels.cs` (pure C# — không phụ thuộc `RevitAPI`, unit-testable trên `net8.0`).
- `AutoDim/Core/Services/`: `AutoDimLayoutEngine.cs`, `AutoDimConfigStorage.cs`.
- `AutoDim/Revit/`: `AutoDimViewResolver.cs`, `AutoDimReferenceResolver.cs`, `AutoDimScannerService.cs`, `AutoDimExecutionService.cs`, `AutoDimExternalHandler.cs`.
- `AutoDim/UI/`: `InteractiveDimCanvas.xaml/.cs`, `AutoDimProWindow.xaml/.cs`.
- `Commands/AutoDimProCommand.cs` (hỗ trợ Hot-Reload `RunInteractive(UIApplication)`).
- `App.cs`: thêm nút **`Auto Dim Pro`** ngay trên tab **`HT Tool C#`** (panel `Precast Dim`).
