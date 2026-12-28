"""RPC framing and Windows job cleanup for isolated browser probes."""
import json
import queue
import ctypes as c
from ctypes import wintypes as w
import time
import threading

k = c.WinDLL('kernel32', use_last_error=True)
k.CloseHandle.argtypes = [w.HANDLE]
k.CreateJobObjectW.argtypes = [c.c_void_p, w.LPCWSTR]
k.CreateJobObjectW.restype = w.HANDLE
k.SetInformationJobObject.argtypes = [w.HANDLE, c.c_int, c.c_void_p, w.DWORD]
k.AssignProcessToJobObject.argtypes = [w.HANDLE, w.HANDLE]
k.TerminateJobObject.argtypes = [w.HANDLE, w.UINT]
k.QueryInformationJobObject.argtypes = [w.HANDLE, c.c_int, c.c_void_p, w.DWORD, c.c_void_p]


class BasicLimits(c.Structure):
    _fields_ = [('process_time', c.c_longlong), ('job_time', c.c_longlong), ('flags', w.DWORD),
                ('min_working_set', c.c_size_t), ('max_working_set', c.c_size_t), ('active_limit', w.DWORD),
                ('affinity', c.c_size_t), ('priority', w.DWORD), ('scheduling', w.DWORD)]


class ExtendedLimits(c.Structure):
    _fields_ = [('basic', BasicLimits), ('io', c.c_ulonglong * 6), ('process_memory', c.c_size_t),
                ('job_memory', c.c_size_t), ('peak_process', c.c_size_t), ('peak_job', c.c_size_t)]


class Accounting(c.Structure):
    _fields_ = [('times', c.c_longlong * 4), ('page_faults', w.DWORD), ('total', w.DWORD),
                ('active', w.DWORD), ('terminated', w.DWORD)]


def checked(value):
    if not value:
        raise c.WinError(c.get_last_error())
    return value


class Job:
    def __init__(self):
        self.lock = threading.Lock()
        self.closed = False
        self.handle = checked(k.CreateJobObjectW(None, None))
        limits = ExtendedLimits()
        limits.basic.flags = 0x2000  # KILL_ON_JOB_CLOSE
        checked(k.SetInformationJobObject(self.handle, 9, c.byref(limits), c.sizeof(limits)))

    def add(self, process):
        checked(k.AssignProcessToJobObject(self.handle, int(process._handle)))

    def active(self):
        accounting = Accounting()
        checked(k.QueryInformationJobObject(self.handle, 1, c.byref(accounting), c.sizeof(accounting), None))
        return accounting.active

    def close(self):
        with self.lock:
            if self.closed:
                return
            checked(k.TerminateJobObject(self.handle, 1))
            deadline = time.monotonic() + 5
            while self.active() and time.monotonic() < deadline:
                time.sleep(.02)
            empty = self.active() == 0
            k.CloseHandle(self.handle)
            self.closed = True
            assert empty, 'Owned process tree did not terminate'


class Rpc:
    def __init__(self, process, handler=lambda *_: None, on_close=lambda: None):
        self.process, self.handler, self.on_close = process, handler, on_close
        self.lock = threading.Lock()
        self.pending = {}
        self.sequence = 0
        self.ready = queue.Queue()
        self.reader = threading.Thread(target=self.read, daemon=True)
        self.reader.start()

    def send(self, value):
        with self.lock:
            self.process.stdin.write(json.dumps(value) + '\n')
            self.process.stdin.flush()

    def read(self):
        try:
            for line in self.process.stdout:
                value = json.loads(line)
                if value.get('ready'):
                    self.ready.put(value)
                elif value.get('event') or 'method' in value:
                    self.handler(self, value)
                else:
                    reply = self.pending.get(value.get('id'))
                    if reply is not None:
                        reply.put(value)
        finally:
            self.on_close()
            for reply in list(self.pending.values()):
                reply.put({'error': {'code': 'PROBE_PROCESS_EXITED'}})

    def request(self, method, params=None, control=False):
        with self.lock:
            self.sequence += 1
            identifier = str(self.sequence)
            reply = queue.Queue()
            self.pending[identifier] = reply
        message = {'id': identifier, 'command': method, **(params or {})} if control else {
            'jsonrpc': '2.0', 'id': identifier, 'method': method, 'params': params or {}}
        self.send(message)
        try:
            result = reply.get(timeout=45)
            if 'error' in result:
                raise RuntimeError('PROBE_RPC_FAILED: ' + method)
            return result.get('result')
        finally:
            self.pending.pop(identifier, None)
