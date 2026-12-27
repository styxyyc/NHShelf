// A separate, simulator-only source for Files and cross-window drag tests.
// It uses only its own bundle and sandbox. No link to the NHshelf library.
#if targetEnvironment(simulator)
import SwiftUI
import UniformTypeIdentifiers

@main
struct TestDocuments: App {
    @State private var files: [URL] = []
    @State private var error: String?

    var body: some Scene {
        WindowGroup {
            NavigationStack {
                VStack(spacing:22) {
                    ForEach(files,id:\.self) { file in
                        Label(file.lastPathComponent,systemImage:"doc.zipper")
                            .font(.headline).padding(20)
                            .background(.blue.opacity(0.10),in:RoundedRectangle(cornerRadius:14))
                            .contentShape(Rectangle())
                            .accessibilityIdentifier("fixture-" + file.pathExtension)
                            .onDrag {
                                let item = NSItemProvider()
                                let kind = UTType(filenameExtension:file.pathExtension) ?? .zip
                                item.suggestedName = file.lastPathComponent
                                item.registerFileRepresentation(forTypeIdentifier:kind.identifier,
                                                                fileOptions:[],visibility:.all) { complete in
                                    complete(file,false,nil)
                                    return nil
                                }
                                return item
                            }
                    }
                    if let error { Text(error) }
                }
                .navigationTitle("自制样本")
                .onAppear {
                    if files.isEmpty {
                        do {
                            files = try ["NH-CBZ.cbz","NH-ZIP.zip"].map { name in
                                let source = Bundle.main.bundleURL.appendingPathComponent(name)
                                let target = URL.documentsDirectory.appendingPathComponent(name)
                                if !FileManager.default.fileExists(atPath:target.path) {
                                    try FileManager.default.copyItem(at:source,to:target)
                                }
                                return target
                            }
                        } catch { self.error = "复制样本失败" }
                    }
                }
            }
        }
    }
}
#endif

