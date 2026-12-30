# Handoff: Chuyển đổi `Precast Model` sang C# Revit Add-in (`HT.PrecastModel`)

## Task
Chuyển đổi công cụ `Precast Model.pushbutton` (pyRevit IronPython) sang Revit Add-in viết bằng C# native (`.NET Framework 4.8` cho Revit 2024, sẵn cấu trúc mở rộng Revit 2025/2026), giữ nguyên 100% quy ước hình học/rải cấu kiện (`± i * Space` từ tâm CG) và tương thích file cấu hình `%APPDATA%\HT_Tool\Precast_Model.json`.

- **Nhánh git:** `gemini/precast-model-csharp`
- **Spec:** `docs/specs/003-precast-model-csharp.md`

## File đã sửa / tạo mới
- `RevitAddins/HT.PrecastModel/HT.PrecastModel.sln`
- `RevitAddins/HT.PrecastModel/.gitignore`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/HT.PrecastModel.csproj`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/HT.PrecastModel.addin`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/App.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Commands/PrecastModelCommand.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Commands/ReloadCSharpCommand.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Resources/reload_icon.png`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Core/Models/PrecastSettings.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Core/Models/WallMetrics.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Core/Models/PlacementPlan.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Core/Services/PrecastCalculator.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Core/Services/ConfigStorage.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Revit/SelectionFilters.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Revit/FamilyCatalogService.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Revit/GeometryHelper.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Revit/PrecastPlacementService.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/UI/PrecastModelWindow.xaml`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/UI/PrecastModelWindow.xaml.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/UI/PreviewCanvasRenderer.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Resources/icon.png`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Resources/config.default.json`
- `RevitAddins/HT.PrecastModel/tests/HT.PrecastModel.Tests/HT.PrecastModel.Tests.csproj`
- `RevitAddins/HT.PrecastModel/tests/HT.PrecastModel.Tests/PrecastCalculatorTests.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Core/Models/MeshData.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Core/Services/PreviewTransformMath.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Core/Services/FaceClassificationHelper.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Core/Services/CurvedWallMath.cs`
- `RevitAddins/HT.PrecastModel/tests/HT.PrecastModel.Tests/FaceClassificationHelperTests.cs`
- `RevitAddins/HT.PrecastModel/tests/HT.PrecastModel.Tests/CurvedWallMathTests.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Revit/RevitMeshExtractor.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/UI/Scene3DBuilder.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/UI/Real3DPreviewControl.xaml`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/UI/Real3DPreviewControl.xaml.cs`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/UI/Real2DPreviewControl.xaml`
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/UI/Real2DPreviewControl.xaml.cs`
- `RevitAddins/HT.PrecastModel/tests/HT.PrecastModel.Tests/PreviewTransformMathTests.cs`
- `RevitAddins/HT.PrecastModel/scripts/install_revit2024.ps1`
- `RevitAddins/HT.PrecastModel/scripts/hot_build.ps1`
- `RevitAddins/HT.PrecastModel/README.md`
- `RevitAddins/HT.PrecastModel/scripts/package_release.ps1`
- `RevitAddins/HT.PrecastModel/release/Revit2024/HT.PrecastModel.dll`
- `RevitAddins/HT.PrecastModel/release/Revit2024/HT.PrecastModel.addin`
- `RevitAddins/HT.PrecastModel/release/Revit2024/Install_Revit2024_NoSDK.bat`
- `RevitAddins/HT.PrecastModel/pyrevit_hotreload/` (`Precast Model C#.pushbutton`, `Reload C#.pushbutton`)
- `GEMINI.md` (Mục II, Bài học #27)
- `docs/specs/003-precast-model-csharp.md`
- `docs/COORDINATION.md`

## Quyết định & lý do
1. **Single-DLL zero-dependency deployment (`HT.PrecastModel.dll` ~78 KB):** Dùng `DataContractJsonSerializer` có sẵn trong .NET và nhúng `icon.png` + `config.default.json` làm EmbeddedResource để tránh xung đột phiên bản DLL (`Newtonsoft.Json` / `System.Text.Json`) với pyRevit hoặc các add-in Revit khác.
2. **Single Source of Truth (`PrecastCalculator.ComputePlan` → `PlacementPlan`):** Loại bỏ trùng lặp logic giữa bản vẽ xem trước 2D (`PreviewCanvasRenderer`) và đặt thực tế 3D (`PrecastPlacementService`).
3. **Tương thích ngược hoàn toàn:** Giữ nguyên quy ước `± i * Space` tính từ tâm CG, giữ nguyên bộ lọc Family EN+VI, và đọc/ghi chung file `%APPDATA%\HT_Tool\Precast_Model.json`.
4. **Cải tiến an toàn theo `GEMINI.md` Mục II:** Kiểm tra null cho `FerruleSymbol`, chiếu vuông góc `ProjectPointOnFace`, fallback case-insensitive cho `X dimenstion` và `Prop Height`, gọi `doc.Regenerate()` trước `Commit()` và `uidoc.RefreshActiveView()` sau `Commit()`, và gắn `WindowInteropHelper.Owner` vào cửa sổ Revit chính.
5. **Ribbon riêng `HT Tool C#`:** Không xung đột với tab pyRevit `HT Tool` hiện có khi chạy song song.

## Bằng chứng
- **Toolchain:** Đã cài `.NET SDK 8.0.428` (`winget install Microsoft.DotNet.SDK.8`).
- **Build (`dotnet build -c Release`):** `Build succeeded. 0 Warning(s), 0 Error(s)`.
- **Unit Tests (`dotnet test -c Release`):** `Total tests: 29, Passed: 29` (17 test tính tọa độ/JSON + 6 test 3D/2D & góc xoay `BasisX` + 2 test phân loại mặt + 4 test tường cong `Arc` khớp số liệu thật tường `1977757`: mặt lồi `3023.8 mm`, mặt lõm `2788.2 mm`, mặt Rebate `2819.6 mm`).
- **Kiểm chứng thực tế trên Revit 2024 (`261125_GWH - Hunter Precast_Solace_OS`):** Đã kiểm chứng cả tường thẳng và tường cong `1977757` + rebate `3363052`, khắc phục triệt để lỗi xoay ngang $90^\circ$ trên `CylindricalFace` bằng `AlignInstanceBasisX`.
- **Đóng gói Release cho máy công ty:** Đã đóng gói sạch vào `RevitAddins/HT.PrecastModel/release/Revit2024/` (`HT.PrecastModel.dll` 160 KB + `HT.PrecastModel.addin` + `Install_Revit2024_NoSDK.bat`), cài 1 click không cần `.NET SDK`.
- **Hỗ trợ Tường Cong (`Arc Wall`) & Rebate (`CylindricalFace`):**
  - Trích xuất & cho phép **Pick trực tiếp cả `CylindricalFace`** trên Live 3D View (`Curved Interior R=1925 / L=3024mm`, `Curved Exterior R=1775 / L=2788mm`, `Curved Rebate R=1795 / L=2820mm`).
  - Chiều dài chia khoảng `L_host` tự động thay đổi theo **đúng chiều dài cung của mặt Host đang chọn**; toàn bộ 6 cấu kiện uốn bám cung tròn 3D với pháp tuyến hướng tâm cục bộ (`OffsetFromHost = 0.0 mm`) và tiếp tuyến 2 đầu riêng biệt cho Edge Lifter.
  - Tự động phát hiện & tùy chọn **Auto-snap Ferrule vào mặt đáy rãnh Rebate (`F08`)** khi chọn Recess; tab `2D Dimensions` tự chuyển sang bản vẽ trải phẳng theo đúng chiều dài cung mặt Host.
- **Interactive 3D Host Face Picking:** Chọn trực tiếp bất kỳ `PlanarFace` nào trên tường 3D bằng nút **`Pick Face`** (có hover highlight) hoặc **`Ctrl + Click`** mọi lúc; tô highlight mặt đang chọn + vẽ mũi tên pháp tuyến 3D, đồng bộ 2 chiều với `CmbHostFace` (`Front/Interior`, `Back/Exterior`, `Edge/Top/Bottom`, `3D Picked`), cập nhật tức thì cả tab 3D & 2D, và truyền thẳng `PlanarFace.Reference` vào `PrecastPlacementService` khi bấm Apply (Bracing tự đi theo mặt Front/Back và giữ an toàn trên mặt bên khi chọn mặt cạnh).
- **Live Preview 3D & 2D Real Model:** Dùng chung `Scene3DBuilder` cho cả **tab `3D Real Model`** (Perspective Orbit/Pan/Zoom) và **tab `2D Dimensions`** (Orthographic 3D Elevation thật + CAD Vector Dimension Overlay với gạch chéo 45°, đường gióng witness lines, nhãn kích thước nền trắng căn giữa tự động, ký hiệu CG chia 4 góc, Zoom/Pan đồng bộ, X-Ray bê tông, lật `Front (AS CAST) ↔ Back Face`).
- **Hot-Reload Workflow:** `scripts/hot_build.ps1` (`--no-incremental` để sinh WPF Pack URI duy nhất không đụng `AppDomain`) + nút thủ công **`Reload C#`** (có sẵn trên cả tab **`HT Tool C#`** standalone lẫn tab **`HT Tool`** pyRevit) cho phép bấm 1 nút trong Revit để rebuild & mở ngay bản C# mới mà không bao giờ cần đóng Revit.
- **Deploy:** Đã cài đặt thành công qua `scripts/install_revit2024.ps1`:
  - `C:\Users\OS\AppData\Roaming\Autodesk\Revit\Addins\2024\HT.PrecastModel\HT.PrecastModel.dll` (78,336 bytes)
  - `C:\Users\OS\AppData\Roaming\Autodesk\Revit\Addins\2024\HT.PrecastModel.addin` (428 bytes)
- **Model Families check (via `revit-mcp` trên `261125_GWH - Hunter Precast_Solace_OS`):** Đã xác nhận các họ `HPCE_Grout Tube`, `HPCE - Void Tube`, `HPCE - Lifter - 10T`, `HPCE - M16 FERRULE`, `HPCE_FERRULE-PROP W BRACING_V3/V4` khớp bộ lọc `FamilyCatalogService`.

## Vấn đề mở
- Revit chỉ nạp file `.addin` mới khi khởi động lại, nên cần người dùng **đóng mở lại Revit 2024** để tab **`HT Tool C# → Precast Model`** xuất hiện và test trực tiếp trên tường thực tế trong model `261125_GWH - Hunter Precast_Solace_OS`.

## Việc tiếp theo
1. Khởi động lại Revit 2024 → mở tab **`HT Tool C#`** → bấm **`Precast Model`** để kiểm thử thực tế Live Preview, đặt 6 nhóm cấu kiện, kiểm tra không bị lệch offset `-125` và nút **`Apply & Select Next`**.
2. Khi muốn mở rộng cho **Revit 2025/2026**, chỉ cần thêm `net8.0-windows` vào `<TargetFrameworks>` trong `HT.PrecastModel.csproj` và trỏ `RevitVersion=2025`.
3. Commit nhánh `gemini/precast-model-csharp` khi người dùng xác nhận test live đạt.
