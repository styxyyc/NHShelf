import Foundation
import Network

enum DownloadPolicy {
    @TaskLocal static var onlyWiFi = false
    static func prepare(_ request: URLRequest) -> URLRequest {
        guard onlyWiFi else { return request }
        var constrained = request
        constrained.allowsCellularAccess = false
        return constrained
    }
}

/// The monitor is created only for a queue containing network transfers.
/// URLRequest also denies cellular transport across in-flight path changes.
@MainActor
final class DownloadNetwork {
    private let monitor = NWPathMonitor()
    init(store: ShelfStore) {
        monitor.pathUpdateHandler = { [weak store,weak self] path in
            let wifi = path.status == .satisfied && path.usesInterfaceType(.wifi)
            Task { @MainActor in
                guard let self, let store, store.active, store.networkWatcher === self else { return }
                store.updateWiFi(wifi)
            }
        }
        monitor.start(queue: DispatchQueue(label: "dev.nhshelf.reader.wifi"))
    }

    func cancel() { monitor.cancel() }
}

extension ShelfStore {
    func waitsForWiFi(_ id: BookID) -> Bool {
        options.downloadWiFi && id.remote != nil && wifiReady != true
    }

    func updateNetworkConstraint() {
        guard active else { return }
        networkWatcher?.cancel()
        networkWatcher = nil
        wifiReady = nil
        if options.downloadWiFi, let running, running.remote != nil { preemptDownload() }
        startQueue()
    }

    func updateWiFi(_ available: Bool) {
        wifiReady = available
        guard options.downloadWiFi && active else { return }
        if !available, let running, running.remote != nil { preemptDownload() }
        if available { startQueue() }
    }
}
