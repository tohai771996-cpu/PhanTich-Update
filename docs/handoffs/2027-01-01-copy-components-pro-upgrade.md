# Handoff: Copy Assembly Components Pro (C# Native) & HT.PrecastModel Release

**Ngày:** 2027-01-01  
**Nhánh:** `gemini/precast-model-csharp`

## 1. Task
- Nâng cấp toàn diện công cụ **Copy Assembly Components** trong Add-in C# `RevitAddins/HT.PrecastModel/`:
  - Dual CAD Studio **Live Preview 2D (Nguồn ↔ Đích)** (Sáng / Dark Blueprint, Zoom/Pan/Fit, cảnh báo trùng `< 25mm`, badge Auto Re-Array, nút Flip/Mirror tức thì).
  - Nâng cấp lõi 3D: **`Auto Re-Array`** cho hàng rải đều (`≥ 3` phần tử, bước lệch `< 8%`, `|ΔL| > 80mm`), **`Proportional`**, lọc mặt **`NF / FF`**, **`Flip 180°`** & **`Mirror Left↔Right`** riêng cho từng tấm Đích, sửa góc xoay trên `CylindricalFace` theo `GEMINI.md` Bài học #27 (`GetTotalTransform().BasisX` + `atan2` quanh `tr.BasisZ`) + nới ngưỡng host rebate `25mm`, hỗ trợ phụ kiện 2 điểm **`LocationCurve`**.
  - Tối ưu hiệu năng **Fast Candidate Scan** (`Wall.Location` + `BoundingBox` không tessellate hàng loạt), lọc nhanh Đích, **`Undo lần chạy vừa rồi`** (1 Transaction), và lưu cấu hình theo dự án (`%APPDATA%\HT_Tool\CopyComponents.json`).
- Đóng gói Release Revit 2024 (`release/Revit2024/HT.PrecastModel.dll`) và đẩy toàn bộ `HT.PrecastModel` lên GitHub.

## 2. File đã sửa / tạo mới
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Core/CopyComponents/CopyComponentsModels.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Core/CopyComponents/CopyCoordinateMath.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Core/CopyComponents/CopyComponentsConfigStorage.cs` *(mới)*
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Revit/CopyComponents/CopyComponentsFrameService.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Revit/CopyComponents/CopyComponentsExecutionService.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/UI/CopyComponents/CopyComponentsPreviewCanvas.xaml` *(mới)*
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/UI/CopyComponents/CopyComponentsPreviewCanvas.xaml.cs` *(mới)*
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/UI/CopyComponents/CopyAssemblyComponentsWindow.xaml`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/UI/CopyComponents/CopyAssemblyComponentsWindow.xaml.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Commands/CopyAssemblyComponentsCommand.cs`
- `RevitAddins/HT.PrecastModel/tests/HT.PrecastModel.Tests/CopyCoordinateMathTests.cs`
- `RevitAddins/HT.PrecastModel/release/Revit2024/HT.PrecastModel.dll` *(packaged)*
- Cùng các cải tiến C# khác đang có sẵn trong `RevitAddins/HT.PrecastModel/` (Curved/Skewed ShopDrawing & AutoDim, PrecastModel 3D/2D).

## 3. Quyết định & lý do
- **Dùng chung 1 lõi toán học thuần C# (`CopyCoordinateMath.BuildPlannedPlacements`)** cho cả `CopyComponentsPreviewCanvas` và `CopyComponentsExecutionService`: loại bỏ hoàn toàn sai lệch giữa hình Live Preview 2D và vị trí đặt thật trong Revit 3D, đồng thời giữ UI Modeless 100% an toàn không gọi Revit API trên UI thread (`GEMINI.md` Bài học #25).
- **Fast Candidate Scan**: tách bước liệt kê danh sách (`Wall.Location` + `BoundingBox`) khỏi bước trích xuất solid/face (`ExtractSolidPointsAndFaces`), giúp mở cửa sổ nhanh trên model 200+ Assembly và chỉ đọc hình học chi tiết khi người dùng Preview/Execute.
- **Undo 1 Transaction**: tách thành viên mới thêm qua `AssemblyInstance.RemoveMemberIds` trước khi `doc.Delete` để không làm bung Assembly đích.

## 4. Bằng chứng
- `dotnet test RevitAddins/HT.PrecastModel/HT.PrecastModel.sln -c Release`: **122/122 PASS** (gồm **22/22** trong `CopyCoordinateMathTests`).
- `scripts/package_release.ps1 -RevitVersion 2024`: **0 Warning / 0 Error**, đóng gói sạch `release/Revit2024/HT.PrecastModel.dll`.
- `scripts/hot_build.ps1 -RevitYear 2024`: **0 Warning / 0 Error**, sẵn sàng Hot-Reload trên Revit 2024.

## 5. Vấn đề mở
- Gói `release/Revit2025` và `release/Revit2026` cần build lại trên máy có cài Revit 2025/2026 (máy hiện tại chỉ cài Revit 2024).

## 6. Việc tiếp theo
- Kiểm thử thực tế nút **Auto Re-Array**, **Flip/Mirror** riêng từng tấm và **Undo** trên nhiều dạng tấm cong/vát khác nhau trong dự án thực tế.
