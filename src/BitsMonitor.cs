using System;
using System.Globalization;
using System.Runtime.InteropServices;

namespace AllsBootLauncher
{
    internal sealed class BitsProgressInfo
    {
        internal string JobName;
        internal ulong BytesTotal;
        internal ulong BytesTransferred;
        internal uint FilesTotal;
        internal uint FilesTransferred;
        internal double SpeedBytesPerSec;
        internal bool IsTransferring;

        internal string FormatProgress(string fallbackLabel)
        {
            string label = fallbackLabel;
            if (string.IsNullOrWhiteSpace(label) && !string.IsNullOrWhiteSpace(JobName))
            {
                label = JobName;
                if (label.StartsWith("MaimaiUpdate-", StringComparison.OrdinalIgnoreCase))
                {
                    label = label.Substring("MaimaiUpdate-".Length);
                }
            }

            double doneMb = BytesTransferred / (1024.0 * 1024.0);
            string speedPart = string.Empty;
            if (SpeedBytesPerSec >= 1024.0 * 100.0)
            {
                double mbps = SpeedBytesPerSec / (1024.0 * 1024.0);
                speedPart = ", " + mbps.ToString("0.0", CultureInfo.InvariantCulture) + " MB/s";
            }

            string prefix = string.IsNullOrWhiteSpace(label) ? "正在下载" : ("正在下载 " + label);
            if (BytesTotal > 0 && BytesTotal != ulong.MaxValue)
            {
                double totalMb = BytesTotal / (1024.0 * 1024.0);
                double pct = Math.Min(100.0, Math.Max(0.0, (BytesTransferred * 100.0) / BytesTotal));
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}: {1:0}% ({2:0.0}/{3:0.0} MB{4})",
                    prefix, pct, doneMb, totalMb, speedPart);
            }

            if (BytesTransferred > 0)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}: 已下载 {1:0.0} MB{2}",
                    prefix, doneMb, speedPart);
            }

            return prefix + " (连接中...)";
        }
    }

    internal sealed class BitsMonitor
    {
        private const uint BG_JOB_ENUM_ALL_USERS = 0x0001;

        private enum BG_JOB_STATE
        {
            BG_JOB_STATE_QUEUED = 0,
            BG_JOB_STATE_CONNECTING = 1,
            BG_JOB_STATE_TRANSFERRING = 2,
            BG_JOB_STATE_SUSPENDED = 3,
            BG_JOB_STATE_ERROR = 4,
            BG_JOB_STATE_TRANSIENT_ERROR = 5,
            BG_JOB_STATE_TRANSFERRED = 6,
            BG_JOB_STATE_ACKNOWLEDGED = 7,
            BG_JOB_STATE_CANCELLED = 8
        }

        [StructLayout(LayoutKind.Sequential, Pack = 8)]
        private struct BG_JOB_PROGRESS
        {
            public ulong BytesTotal;
            public ulong BytesTransferred;
            public uint FilesTotal;
            public uint FilesTransferred;
        }

        [ComImport]
        [Guid("4991d34b-80a1-4291-83b6-3328366b9097")]
        private class BackgroundCopyManager { }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("5ce34c0d-0dc9-4c1f-897c-daa1b78cee7c")]
        private interface IBackgroundCopyManager
        {
            void CreateJob([MarshalAs(UnmanagedType.LPWStr)] string displayName, int type, out Guid jobId, out IBackgroundCopyJob job);
            void GetJob(ref Guid jobId, out IBackgroundCopyJob job);
            void EnumJobs(uint dwFlags, out IEnumBackgroundCopyJobs enumJobs);
            void GetErrorDescription(int hResult, uint languageId, [MarshalAs(UnmanagedType.LPWStr)] out string errorDescription);
        }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("1af4f612-3b71-466f-8f58-7b6f73ac57ad")]
        private interface IEnumBackgroundCopyJobs
        {
            [PreserveSig]
            int Next(uint celt, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] IBackgroundCopyJob[] rgelt, out uint pceltFetched);
            void Skip(uint celt);
            void Reset();
            void Clone(out IEnumBackgroundCopyJobs enumJobs);
            void GetCount(out uint count);
        }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("37668d37-507e-4160-9316-26306d150b12")]
        private interface IBackgroundCopyJob
        {
            void AddFileSet(uint cFileCount, IntPtr pFileSet);
            void AddFile([MarshalAs(UnmanagedType.LPWStr)] string remoteUrl, [MarshalAs(UnmanagedType.LPWStr)] string localName);
            void EnumFiles(out IntPtr enumFiles);
            void Suspend();
            void Resume();
            void Cancel();
            void Complete();
            void GetId(out Guid pVal);
            void GetType(out int pVal);
            void GetProgress(out BG_JOB_PROGRESS pVal);
            void GetTimes(IntPtr pVal);
            void GetState(out BG_JOB_STATE pVal);
            void GetError(out IntPtr ppError);
            void GetOwner([MarshalAs(UnmanagedType.LPWStr)] out string pVal);
            void SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string val);
            void GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pVal);
        }

        private string lastJobName;
        private ulong lastBytes;
        private DateTime lastSampleAt = DateTime.MinValue;
        private double smoothedSpeed;

        internal void Reset()
        {
            lastJobName = null;
            lastBytes = 0;
            lastSampleAt = DateTime.MinValue;
            smoothedSpeed = 0;
        }

        internal BitsProgressInfo QueryActiveTransfer(string preferredPrefix)
        {
            IBackgroundCopyManager manager = null;
            IEnumBackgroundCopyJobs enumerator = null;
            try
            {
                manager = (IBackgroundCopyManager)new BackgroundCopyManager();
                manager.EnumJobs(0, out enumerator);
                if (enumerator == null) return null;

                BitsProgressInfo preferred = null;
                BitsProgressInfo fallback = null;
                var batch = new IBackgroundCopyJob[1];
                uint fetched;
                while (enumerator.Next(1, batch, out fetched) == 0 && fetched == 1)
                {
                    var job = batch[0];
                    if (job == null) continue;
                    try
                    {
                        BG_JOB_STATE state;
                        job.GetState(out state);
                        if (state != BG_JOB_STATE.BG_JOB_STATE_CONNECTING &&
                            state != BG_JOB_STATE.BG_JOB_STATE_TRANSFERRING &&
                            state != BG_JOB_STATE.BG_JOB_STATE_QUEUED)
                        {
                            continue;
                        }

                        string name;
                        job.GetDisplayName(out name);
                        BG_JOB_PROGRESS prog;
                        job.GetProgress(out prog);

                        var info = new BitsProgressInfo
                        {
                            JobName = name ?? string.Empty,
                            BytesTotal = prog.BytesTotal,
                            BytesTransferred = prog.BytesTransferred,
                            FilesTotal = prog.FilesTotal,
                            FilesTransferred = prog.FilesTransferred,
                            IsTransferring = state == BG_JOB_STATE.BG_JOB_STATE_TRANSFERRING
                        };

                        if (!string.IsNullOrWhiteSpace(preferredPrefix) &&
                            info.JobName.StartsWith(preferredPrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            preferred = info;
                            break;
                        }

                        if (fallback == null && info.IsTransferring)
                        {
                            fallback = info;
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(job);
                    }
                }

                var result = preferred ?? fallback;
                if (result == null)
                {
                    return null;
                }

                var now = DateTime.UtcNow;
                if (string.Equals(lastJobName, result.JobName, StringComparison.OrdinalIgnoreCase) &&
                    lastSampleAt != DateTime.MinValue &&
                    result.BytesTransferred >= lastBytes)
                {
                    double dt = (now - lastSampleAt).TotalSeconds;
                    if (dt >= 0.25)
                    {
                        double instant = (result.BytesTransferred - lastBytes) / dt;
                        smoothedSpeed = smoothedSpeed <= 0 ? instant : (smoothedSpeed * 0.6 + instant * 0.4);
                        lastBytes = result.BytesTransferred;
                        lastSampleAt = now;
                    }
                }
                else
                {
                    lastJobName = result.JobName;
                    lastBytes = result.BytesTransferred;
                    lastSampleAt = now;
                    smoothedSpeed = 0;
                }

                result.SpeedBytesPerSec = smoothedSpeed;
                return result;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (enumerator != null) try { Marshal.ReleaseComObject(enumerator); } catch { }
                if (manager != null) try { Marshal.ReleaseComObject(manager); } catch { }
            }
        }
    }
}
