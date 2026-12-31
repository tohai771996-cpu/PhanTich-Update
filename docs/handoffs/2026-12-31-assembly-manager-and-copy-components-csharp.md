# Handoff — Port Assembly Manager & Copy Assembly Components to HT Tool C#

## 1. Task
- Chuyển đổi 100% tính năng công cụ pyRevit **Assembly Manager** (3 Tab Modeless: Quản Lý Precast Assemblies, Kiểm Soát Revision Clouds, Sổ Bản Vẽ Drawing Register + xuất Excel `.xlsx` chuẩn HPCE & CSV) sang C# native trong `HT.PrecastModel`.
- Chuyển đổi 100% tính năng công cụ pyRevit **Copy Assembly Components** (3D Precast Cloner hỗ trợ Tường thẳng & Tường cong Arc, ánh xạ 3 chế độ, Flip 180°, động cơ đặt 4 tầng, chống trùng 25 mm, Lesson 13 bảo vệ tên `AssemblyType`) sang C# native Modeless trong `HT.PrecastModel`.

## 2. File đã sửa / thêm mới
- **Assembly Manager (Tab 1 / 2 / 3):**
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Core/AssemblyManager/AssemblyManagerModels.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Core/AssemblyManager/AssemblyManagerHelpers.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Core/AssemblyManager/DrawingRegisterLogic.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Revit/AssemblyManager/AssemblyDataCollector.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Revit/AssemblyManager/RevisionCloudAuditService.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Revit/AssemblyManager/DrawingRegisterService.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Revit/AssemblyManager/AssemblyMutationService.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Revit/AssemblyManager/AssemblyManagerExternalHandler.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/UI/AssemblyManager/AssemblyManagerWindow.xaml` & `.xaml.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/UI/AssemblyManager/PromptDialog.xaml` & `.xaml.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Commands/AssemblyManagerCommand.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Resources/assembly_manager_icon.png`
- **Copy Assembly Components (3D Precast Cloner):**
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Core/CopyComponents/CopyComponentsModels.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Core/CopyComponents/CopyCoordinateMath.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Revit/CopyComponents/CopyComponentsFrameService.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Revit/CopyComponents/CopyComponentsExecutionService.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Revit/CopyComponents/CopyComponentsExternalHandler.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/UI/CopyComponents/CopyAssemblyComponentsWindow.xaml` & `.xaml.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Commands/CopyAssemblyComponentsCommand.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Resources/copy_components_icon.png`
- **Ribbon, Build & Unit Tests:**
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/App.cs` (thêm panel `Assembly` -> `Assembly Manager` và nút `Copy Assembly Components` trên panel `Precast Model`)
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Commands/ReloadCSharpCommand.cs` (thêm `CommandLink4` mở `Assembly Manager`)
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/HT.PrecastModel.csproj`
  - `RevitAddins/HT.PrecastModel/tests/HT.PrecastModel.Tests/AssemblyManagerLogicTests.cs`
  - `RevitAddins/HT.PrecastModel/tests/HT.PrecastModel.Tests/CopyCoordinateMathTests.cs`
  - `RevitAddins/HT.PrecastModel/release/Revit2024/HT.PrecastModel.dll` (đã đóng gói sẵn trong commit `fe4ca94`)

## 3. Quyết định & Lý do
- **Tích hợp chung single-DLL `HT.PrecastModel.dll`:** Dùng chung tab Ribbon **`HT Tool C#`**, cơ chế `Reload C#` hot-reload không cần đóng Revit, và đa phiên bản Revit 2024 (`net48`) / 2025–2026 (`net8.0-windows`) với `ElementId.Value`.
- **Excel COM Late-Binding (`dynamic`):** Giữ nguyên tắc 0 NuGet dependency runtime, đồng thời tái tạo 100% bố cục Drawing Issue Register chuẩn HPCE (`MS Gothic`, cột ngày xoay dọc, công thức `=LOOKUP(...)`, màu & viền) với `Marshal.ReleaseComObject`.
- **Modeless WPF + `IExternalEventHandler` cho cả 2 công cụ:** Cho phép kỹ sư xoay/zoom 3D tự do trong Revit (soi mặt trước/sau trước khi chọn `Flip 180°` hoặc nhảy nhanh tới Sheet/Cloud).

## 4. Bằng chứng
- **Clean Release Build (Revit 2024 / `net48`):** `0 Warning(s), 0 Error(s)`.
- **Unit Tests:** `dotnet test RevitAddins/HT.PrecastModel/HT.PrecastModel.sln -c Release` → **93 / 93 Passed** (bao gồm 16 test mới cho `AssemblyManagerLogicTests` và 10 test mới cho `CopyCoordinateMathTests`).
- **Git Remote:** Mã nguồn 2 công cụ + DLL Release 2024 đã nằm trên `origin/gemini/precast-model-csharp` tại commit `fe4ca94`.

## 5. Vấn đề mở
- `release/Revit2025` & `release/Revit2026` cần build lại trên máy có cài Revit 2025/2026 để cập nhật DLL đa phiên bản.

## 6. Việc tiếp theo
- Kiểm thử thực tế 2 công cụ mới trên Revit Model thực (Renumber đa Sheet `.1/.2`, Export Excel Drawing Register, Copy Components tường thẳng & tường cong Arc + Flip 180°).
