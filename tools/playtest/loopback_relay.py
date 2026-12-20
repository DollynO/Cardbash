"""UDP delay and packet loss between one playtest client and its loopback host."""
import heapq
import select
import socket
import threading
import time


class LoopbackRelay:
    def __init__(self, delay=0.05, drop_every=9):
        self.delay = delay
        self.drop_every = drop_every
        self.upstream_paused = threading.Event()
        self.downstream_paused = threading.Event()
        self.closed = threading.Event()
        self.socket = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        self.socket.bind(("127.0.0.1", 0))
        self.port = self.socket.getsockname()[1]
        self.downstream_bytes = 0
        self.ip_bytes = [0, 0]
        self.packets = [0, 0]
        self.input_packets = 0
        self.dropped = 0
        self.worker = None

    def forward_to(self, port):
        self.worker = threading.Thread(target=self._run, args=(("127.0.0.1", port),))
        self.worker.start()

    def _run(self, host):
        client = None
        pending = []
        received = {True: 0, False: 0}
        sequence = 0
        while not self.closed.is_set():
            now = time.monotonic()
            while pending and pending[0][0] <= now:
                _, _, destination, packet = heapq.heappop(pending)
                if not (self.upstream_paused if destination == host else self.downstream_paused).is_set():
                    self.socket.sendto(packet, destination)
            timeout = min(0.02, max(0, pending[0][0] - now)) if pending else 0.02
            if not select.select([self.socket], [], [], timeout)[0]:
                continue
            packet, source = self.socket.recvfrom(65535)
            upstream = source != host
            if upstream and client is None:
                client = source
            if client is None or (upstream and source != client):
                continue
            received[upstream] += 1
            self.ip_bytes[upstream] += len(packet) + 28  # IPv4 and UDP headers
            self.packets[upstream] += 1
            if upstream and b"CBIS" in packet:
                self.input_packets += 1
            if not upstream:
                self.downstream_bytes += len(packet)
            paused = self.upstream_paused if upstream else self.downstream_paused
            if (self.drop_every and received[upstream] % self.drop_every == 0) or paused.is_set():
                self.dropped += 1
                continue
            sequence += 1
            heapq.heappush(pending, (time.monotonic() + self.delay, sequence, host if upstream else client, packet))

    def __enter__(self):
        return self

    def __exit__(self, *exc):
        self.closed.set()
        if self.worker:
            self.worker.join()
        self.socket.close()
