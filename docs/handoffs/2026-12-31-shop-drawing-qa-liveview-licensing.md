# Handoff — Shop Drawing Pro QA Fixes, CAD Live View (Tab 1 & 2) & RSA-2048 Licensing (Tab 3)

## 1. Task
- Chạy kiểm thử đối chiếu **Shop Drawing Pro C# (cả 3 gói A / B / C)** lấy Sheet mẫu `L2P018` cho 3 Assembly ở các hướng và hình dạng khác nhau (`L2P003` ngược 180°, `L2P010` vuông góc dài +940mm, `L2P024` vát chéo 30° ngắn -1094mm chỉ có CP1 1 bên), phân tích và khắc phục toàn bộ lỗi phát hiện.
- Nâng cấp **Live View 2 chế độ** (Mặt đứng tấm đích kéo đường cắt Section `A`/`B` + Bố cục A3 kéo Viewport/Schedule, 2 giao diện CAD Sáng / Dark Blueprint, Zoom/Pan) áp dụng cho **Gói 1 & Gói 2**, kèm tự động ghi nhớ Sheet mẫu theo từng dự án Revit.
- Xây dựng hệ thống **bản quyền RSA-2048 Offline** khóa riêng **Gói C (Tab 3 — Full Clone 3.0)** theo Machine ID + ngày hết hạn, kèm ứng dụng WPF riêng `HT.LicenseGen` cho chủ sở hữu.

## 2. File đã sửa / thêm mới
- **Core Shop Drawing & Persistence:**
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Core/ShopDrawing/ShopDrawingModels.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Core/ShopDrawing/ShopDrawingMath.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Core/ShopDrawing/ShopDrawingConfigStorage.cs` *(mới)*
- **Core Licensing (RSA-2048 Offline — Public Key only):**
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Core/Licensing/LicenseModels.cs` *(mới)*
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Core/Licensing/MachineFingerprint.cs` *(mới)*
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Core/Licensing/FullCloneLicenseService.cs` *(mới)*
- **Revit Engines (Shop Drawing + Auto Dim Pro):**
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Revit/ShopDrawing/ShopDrawingCloneService.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Revit/ShopDrawing/SheetTemplateAnalyzer.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Revit/ShopDrawing/SheetLayoutBuilderService.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Revit/ShopDrawing/ShopDrawingExecutionOrchestrator.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Revit/ShopDrawing/ShopDrawingExternalHandler.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/Revit/AutoDim/AutoDimReferenceResolver.cs`
- **WPF UI & Owner Keygen Tool:**
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/UI/ShopDrawing/SheetPreviewCanvas.xaml` & `.xaml.cs`
  - `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/UI/ShopDrawing/ShopDrawingProWindow.xaml` & `.xaml.cs`
  - `RevitAddins/HT.PrecastModel/tools/HT.LicenseGen/` *(mới — chỉ cho chủ sở hữu, không nằm trong gói Release người dùng)*
- **Tests, Release & Docs:**
  - `RevitAddins/HT.PrecastModel/tests/HT.PrecastModel.Tests/ShopDrawingMathTests.cs`
  - `RevitAddins/HT.PrecastModel/tests/HT.PrecastModel.Tests/FullCloneLicenseTests.cs` *(mới)*
  - `RevitAddins/HT.PrecastModel/release/Revit2024/HT.PrecastModel.dll`
  - `.gitignore` (chặn tuyệt đối `*_PrivateKey.xml`, `*.lic`, `issued_keys.csv`, `.ht_license_keys/`)
  - `GEMINI.md` (bổ sung Bài học #28)

## 3. Quyết định & Lý do
- **Orientation-Aware Dimension Reference Resolution (Bài học #28):** `HPCE_M20_Ferrule` xoay 90° giữa `L2P018` và 3 tấm đích khiến `SilentFailuresPreprocessor` âm thầm xóa sạch tham chiếu lúc `tx.Commit()`. So sánh `GetTransform()` (`SrcAbsDotX/Y`) + kiểm tra hướng hình học `Reference` giúp bất biến theo mọi góc xoay 0°/90°/180°/270°.
- **Multi-suffix `ExpandFullBand` + `EdgeSideGuard` + `isElevationView` guard:** Khắc phục mất tấm `CP1` dưới (`n=7→9`), chặn nhảy mép `[4911, 200]` trên `L2P024`, chống lật `Void Tube 700` ra `[0]` mà vẫn giữ chuẩn `[100, 100]` trên `Section A`.
- **Auto Dim Pro bevel fix:** `GetWallBoundaryEdges` sắp xếp theo `(Math.Round(pos, 3), -dotFront)` thay vì lọc bỏ mặt sau `FF`, sửa dứt điểm lỗi hụt `124mm` (`5002→5126`, `5772→5879`) trên tường vát `L2P024`.
- **RSA-2048 Offline Licensing:** Dùng `RSACryptoServiceProvider` + `SHA256` chuẩn .NET (0 phụ thuộc ngoài, chạy đồng nhất `net48` & `net8.0`), Private Key nằm ngoài repo tại `%USERPROFILE%\.ht_license_keys\HT_FullClone_PrivateKey.xml`, chặn 2 lớp (UI + `ShopDrawingExecutionOrchestrator`).

## 4. Bằng chứng
- **Unit Tests:** `dotnet test RevitAddins/HT.PrecastModel/HT.PrecastModel.sln -c Release` → **93/93 PASS**, 0 Warning / 0 Error.
- **Live Revit 2024 Verification (`261125_GWH - Hunter Precast_Tempo_OS`):**
  - Gói A (`LayoutOnly`): 3/3 PASS (`+4V, +2S`, đúng tỷ lệ & 3D wall-frame).
  - Gói B (`SheetAndAutoDim`): 3/3 PASS; `L2P024` đạt đúng `[5126]` / `[5879]` / `[366..250]` / `[323..125]` / `[95, 95]`.
  - Gói C (`FullClone`): 3/3 PASS, **0 đoạn Dim `0mm`**, `CP1` đủ `n=9`, `Ferrule` đủ `17/19/15` đoạn, `FilledRegion` tự co giãn `7160/5126mm`, xóa sạch leader mồ côi `L2P024`, TextNote số lượng động chính xác (`13/V70`, `18/F20G`, `9/V70`, `14/F20G`, `2/EL2`), `Sec A` `[[100,100],[200]]`, ảnh PNG đối chiếu trực quan sạch.
- **RSA-2048 End-to-End Check:** Sinh & xác thực thành công Key vĩnh viễn cho máy `HT-4078-8E71-1B8E-EA1A` bằng Public Key nhúng trong DLL.

## 5. Vấn đề mở
- Gói `release/Revit2025` & `release/Revit2026` cần build lại trên máy có cài sẵn Revit 2025/2026 SDK/DLLs (máy nhà hiện có Revit 2024).
- Cần sao lưu thủ công file Private Key `C:\Users\OS\.ht_license_keys\HT_FullClone_PrivateKey.xml` sang nơi an toàn nếu muốn dùng `HT.LicenseGen` ở máy công ty.

## 6. Việc tiếp theo
- Kéo nhánh `gemini/precast-model-csharp` tại máy công ty, build lại `release/Revit2025` & `release/Revit2026` nếu cần phân phối đa phiên bản.
- Test mở rộng Shop Drawing Pro trên các tấm có cửa mở (`Opening`) và nhiều chiều cao khác nhau.
