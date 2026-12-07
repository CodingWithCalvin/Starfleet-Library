import SwiftUI
import AVFoundation
import VisionKit

struct ScanCode: Equatable {
    var value: String
    var supplement: String?
    var format: String?

    init(raw: String) {
        let parts = raw.components(separatedBy: "+")
        value = parts.first?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        supplement = parts.count > 1 ? parts.dropFirst().joined(separator: "+").trimmingCharacters(in: .whitespacesAndNewlines) : nil
    }
    var display: String { [value, supplement].compactMap { $0 }.joined(separator: " + ") }
    var query: [String: String] {
        var result = ["code": value]
        result["format"] = format
        if let supplement, !supplement.isEmpty { result["supplement"] = supplement }
        return result
    }
}

struct LookupScanner: View {
    let onCode: (ScanCode) -> Void
    @Environment(\.dismiss) private var dismiss
    @State private var entry = ""
    @State private var addOn = ""
    @State private var cameraCode: ScanCode?
    @State private var issue = ""
    @State private var cameraReady = false
    @State private var cameraMessage = ""
    @State private var delivered = false

    var body: some View {
        NavigationStack {
            Form {
                Section("Camera") {
                    if cameraReady {
                        NativeCamera { value in
                            cameraCode = value
                            entry = value.value
                            addOn = value.supplement ?? ""
                            issue = ""
                        } onError: { reason in
                            cameraMessage = reason
                            cameraReady = false
                        }
                        .frame(height: 230)
                        .listRowInsets(EdgeInsets())
                        Text("Tap the barcode in the camera view. Include the small add-on next to a comic’s barcode.")
                            .font(.footnote).foregroundStyle(.secondary)
                    } else if cameraMessage.isEmpty { ProgressView("Opening camera") }
                    else { Text(cameraMessage).foregroundStyle(.secondary) }
                }
                Section {
                    TextField("ISBN or barcode", text: $entry)
                        .keyboardType(.asciiCapable).textInputAutocapitalization(.characters).autocorrectionDisabled()
                        .onChange(of: entry) { _, _ in issue = "" }
                    TextField("Comic add-on (optional)", text: $addOn).keyboardType(.numberPad)
                        .onChange(of: addOn) { _, _ in issue = "" }
                    if !issue.isEmpty { Text(issue).foregroundStyle(.red).accessibilityLabel("Error: " + issue) }
                    Button("Use barcode") {
                        let barcode = ScanCode(raw: entry)
                        let extra = addOn.trimmingCharacters(in: .whitespacesAndNewlines)
                        guard !barcode.value.isEmpty else { issue = "Scan or enter an ISBN or retail barcode."; return }
                        var code = barcode
                        if cameraCode?.value == code.value { code.format = cameraCode?.format }
                        if !extra.isEmpty { code.supplement = extra }
                        if let suffix = code.supplement,
                           !([2, 5].contains(suffix.count) && suffix.allSatisfy({ $0.isASCII && $0.isNumber })) {
                            issue = "The add-on must have two or five digits."; return
                        }
                        guard !delivered else { return }
                        delivered = true
                        dismiss()
                        onCode(code)
                    }
                } header: { Text("Barcode") }
            }
            .navigationTitle("Scan barcode").navigationBarTitleDisplayMode(.inline)
            .toolbar { ToolbarItem(placement: .cancellationAction) { Button("Cancel") { dismiss() } } }
            .task {
                guard DataScannerViewController.isSupported else {
                    cameraMessage = "Live scanning is unavailable on this device. Enter the barcode below."; return
                }
                var permission = AVCaptureDevice.authorizationStatus(for: .video)
                if permission == .notDetermined {
                    _ = await AVCaptureDevice.requestAccess(for: .video)
                    permission = AVCaptureDevice.authorizationStatus(for: .video)
                }
                guard !Task.isCancelled else { return }
                cameraReady = permission == .authorized && DataScannerViewController.isAvailable
                if !cameraReady {
                    cameraMessage = "Camera unavailable. Enter the barcode below or enable camera access in Settings."
                }
            }
        }
    }
}

private struct NativeCamera: UIViewControllerRepresentable {
    let onCode: (ScanCode) -> Void
    let onError: (String) -> Void

    func makeCoordinator() -> Coordinator { Coordinator(self) }

    func makeUIViewController(context: Context) -> DataScannerViewController {
        let controller = DataScannerViewController(
            recognizedDataTypes: [.barcode(symbologies: [.ean13, .ean8, .upce])],
            qualityLevel: .balanced, recognizesMultipleItems: false, isHighFrameRateTrackingEnabled: false,
            isPinchToZoomEnabled: true, isGuidanceEnabled: true, isHighlightingEnabled: true)
        controller.delegate = context.coordinator
        return controller
    }

    func updateUIViewController(_ controller: DataScannerViewController, context: Context) {
        if !controller.isScanning {
            do { try controller.startScanning() }
            catch { Task { @MainActor in onError("Camera unavailable. Enter the barcode below.") } }
        }
    }

    static func dismantleUIViewController(_ controller: DataScannerViewController, coordinator: Coordinator) {
        controller.stopScanning()
    }

    final class Coordinator: NSObject, DataScannerViewControllerDelegate {
        let parent: NativeCamera
        init(_ parent: NativeCamera) { self.parent = parent }
        func dataScanner(_ dataScanner: DataScannerViewController, didTapOn item: RecognizedItem) {
            guard case let .barcode(barcode) = item, let payload = barcode.payloadStringValue else { return }
            var code = ScanCode(raw: payload)
            switch barcode.observation.symbology {
            case .upce: code.format = "upc_e"
            case .ean8: code.format = "ean_8"
            case .ean13: code.format = "ean_13"
            default: break
            }
            code.supplement = barcode.observation.supplementalPayloadString
            parent.onCode(code)
        }
        func dataScanner(_ dataScanner: DataScannerViewController, becameUnavailableWithError error: DataScannerViewController.ScanningUnavailable) {
            parent.onError("Camera unavailable. Enter the barcode below.")
        }
    }
}
