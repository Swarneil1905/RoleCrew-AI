'use strict';
const koffi = require('koffi');
const kernel = koffi.load('kernel32.dll');
const createJob = kernel.func('void * __stdcall CreateJobObjectW(void *attributes, void *name)');
const setLimits = kernel.func('int __stdcall SetInformationJobObject(void *job, int kind, void *limits, unsigned int size)');
const openProcess = kernel.func('void * __stdcall OpenProcess(unsigned int rights, int inherit, unsigned int pid)');
const assign = kernel.func('int __stdcall AssignProcessToJobObject(void *job, void *process)');
const close = kernel.func('int __stdcall CloseHandle(void *handle)');

// JOBOBJECT_EXTENDED_LIMIT_INFORMATION, named fields keep native alignment on 32- and 64-bit systems.
const basic = koffi.struct({
  perProcessTime: 'int64_t', perJobTime: 'int64_t', flags: 'uint32_t',
  minWorkingSet: 'size_t', maxWorkingSet: 'size_t', activeLimit: 'uint32_t',
  affinity: 'uintptr_t', priority: 'uint32_t', scheduling: 'uint32_t'
});
const extended = koffi.struct({
  basic, ioCounters: koffi.array('uint64_t', 6), processMemoryLimit: 'size_t',
  jobMemoryLimit: 'size_t', peakProcessMemoryUsed: 'size_t', peakJobMemoryUsed: 'size_t'
});

function containCore(child) {
  if (!child.pid) return; // spawn emits its own error if the binary is missing.
  const job = createJob(null, null);
  if (!job) throw new Error('Could not create the core job.');
  try {
    const limits = Buffer.alloc(koffi.sizeof(extended));
    koffi.encode(limits, extended, { basic: { flags: 0x2000 } }); // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
    if (!setLimits(job, 9, limits, limits.length)) throw new Error('Could not set core job limits.');
    const processHandle = openProcess(0x101, 0, child.pid); // PROCESS_SET_QUOTA | PROCESS_TERMINATE
    if (!processHandle) throw new Error('Could not open the new core.');
    try {
      if (!assign(job, processHandle)) throw new Error('Could not contain the new core.');
    } finally { close(processHandle); }
  } catch (error) {
    close(job);
    throw error;
  }
  child.once('exit', () => close(job));
}

module.exports = { containCore };

