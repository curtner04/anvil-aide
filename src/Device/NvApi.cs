using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace AnvilAide.Device
{
    /// <summary>One NVIDIA GPU as NVAPI reports it (only what the BlueStacks GPU pin needs).</summary>
    public sealed class NvidiaGpu
    {
        public string Name = "";
        /// <summary>NvAPI_GPU_GetPCIIdentifiers DeviceId: device in the high 16 bits, vendor (0x10DE) in the low 16 bits.</summary>
        public uint DeviceId;
        public uint SubSystemId;
        public uint Bus;
        public uint Slot;
        public uint ArchitectureId;
        public uint ImplementationId;
        public uint RevisionId;
        /// <summary>NvAPI_GPU_GetPhysicalFrameBufferSize, in KiB.</summary>
        public uint FrameBufferKb;
    }

    /// <summary>
    /// The NVIDIA driver, as far as the BlueStacks GPU pin needs it: the installed GPUs and the driver profile setting
    /// "Preferred OpenGL GPU". Behind an interface so tests use a fake and never touch the real driver profile.
    /// </summary>
    public interface INvidiaDriver
    {
        /// <summary>False when nvapi64.dll is missing (no NVIDIA GPU or driver) or cannot start. <see cref="Problem"/> says why.</summary>
        bool Available { get; }
        string Problem { get; }
        List<NvidiaGpu> Gpus();
        /// <summary>
        /// The current "Preferred OpenGL GPU" value of the profile the driver applies to <paramref name="playerPath"/> (looked up with the
        /// FULL path), or null when the profile has no value or no profile covers the program.
        /// </summary>
        string ReadOpenGlGpu(string playerPath);
        /// <summary>Sets "Preferred OpenGL GPU" on that profile (creating the "BlueStacks HD-Player GPU" profile when none covers the program) and saves.</summary>
        void WriteOpenGlGpu(string playerPath, string value);
    }

    /// <summary>
    /// NVAPI through nvapi_QueryInterface (no import library, no third-party binary). Every unmanaged allocation is freed and every DRS
    /// session destroyed. A missing nvapi64.dll means "unavailable", never an exception to the caller of <see cref="Available"/>.
    /// </summary>
    public sealed class NvApiDriver : INvidiaDriver
    {
        // NVAPI function ids.
        const uint Initialize = 0x0150E828, EnumPhysicalGPUs = 0xE5AC921F, GpuGetPciIdentifiers = 0x2DDFB66E, GpuGetArchInfo = 0xD8265D24,
            GpuGetBusId = 0x1BE0B8E5, GpuGetBusSlotId = 0x2A0A350F, GpuGetFullName = 0xCEEE8E9F, GpuGetFrameBufferSize = 0x46FBEB03,
            DrsCreateSession = 0x0694D52E, DrsLoadSettings = 0x375DBD6B, DrsSaveSettings = 0xFCBC7E14, DrsDestroySession = 0xDAD9CFF8,
            DrsFindApplicationByName = 0xEEE566B2, DrsGetSetting = 0x73BF8338, DrsSetSetting = 0x577DD202, DrsFindProfileByName = 0x7E4A9A0B,
            DrsCreateProfile = 0xCC176068, DrsCreateApplication = 0x4347A9DE;

        /// <summary>Setting id of "Preferred OpenGL GPU" (string type).</summary>
        public const uint PreferredOpenGlGpuSetting = 0x20D0F3E6;
        const int StringSettingType = 3;            // NVDRS_WSTRING_TYPE
        const int SettingNotFound = -160;           // NVAPI_SETTING_NOT_FOUND
        public const string FallbackProfileName = "BlueStacks HD-Player GPU";

        // Struct sizes and offsets (verified live): version = size | (1 << 16).
        const int UnicodeBytes = 4100;
        const int ApplicationSize = 12296, ProfileSize = 4116, SettingSize = 12320;
        const int SettingIdOffset = 4100, SettingTypeOffset = 4104, SettingCurrentValueOffset = 4100 + 20 + 4100;

        [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface")]
        static extern IntPtr QueryInterface(uint id);

        delegate int FnInit();
        delegate int FnEnumGpus([Out] IntPtr[] handles, out int count);
        delegate int FnPci(IntPtr gpu, out uint device, out uint sub, out uint rev, out uint ext);
        delegate int FnPtr(IntPtr gpu, IntPtr data);
        delegate int FnUint(IntPtr gpu, out uint value);
        delegate int FnName(IntPtr gpu, StringBuilder name);
        delegate int FnCreateSession(out IntPtr session);
        delegate int FnSession(IntPtr session);
        delegate int FnFindApp(IntPtr session, [MarshalAs(UnmanagedType.LPWStr)] string app, out IntPtr profile, IntPtr appStruct);
        delegate int FnGetSetting(IntPtr session, IntPtr profile, uint id, IntPtr setting);
        delegate int FnSetSetting(IntPtr session, IntPtr profile, IntPtr setting);
        delegate int FnFindProfile(IntPtr session, [MarshalAs(UnmanagedType.LPWStr)] string name, out IntPtr profile);
        delegate int FnCreateProfile(IntPtr session, IntPtr info, out IntPtr profile);
        delegate int FnCreateApp(IntPtr session, IntPtr profile, IntPtr app);

        readonly object gate = new object();
        bool tried;
        bool available;
        string problem = "";

        public bool Available { get { EnsureInitialized(); return available; } }
        public string Problem { get { EnsureInitialized(); return problem; } }

        void EnsureInitialized()
        {
            lock (gate)
            {
                if (tried) return;
                tried = true;
                try
                {
                    int r = Fn<FnInit>(Initialize)();
                    available = r == 0;
                    if (!available) problem = "NVAPI could not start (error " + r + ").";
                }
                catch (DllNotFoundException) { problem = "No NVIDIA driver (nvapi64.dll) on this PC."; }
                catch (EntryPointNotFoundException) { problem = "The NVIDIA driver does not provide NVAPI."; }
                catch (BadImageFormatException) { problem = "nvapi64.dll could not be loaded."; }
                catch (Exception ex) { problem = "NVAPI failed: " + ex.Message; }
            }
        }

        static T Fn<T>(uint id) where T : class
        {
            IntPtr p = QueryInterface(id);
            if (p == IntPtr.Zero) throw new InvalidOperationException("NVAPI function 0x" + id.ToString("X") + " is not available.");
            return Marshal.GetDelegateForFunctionPointer(p, typeof(T)) as T;
        }

        static void Check(int result, string what)
        {
            if (result != 0) throw new InvalidOperationException("NVAPI " + what + " failed (" + result + ").");
        }

        public List<NvidiaGpu> Gpus()
        {
            var list = new List<NvidiaGpu>();
            if (!Available) return list;
            var handles = new IntPtr[64];
            int count;
            Check(Fn<FnEnumGpus>(EnumPhysicalGPUs)(handles, out count), "EnumPhysicalGPUs");
            for (int i = 0; i < count && i < handles.Length; i++)
            {
                IntPtr h = handles[i];
                var gpu = new NvidiaGpu();
                uint rev, ext;
                if (Fn<FnPci>(GpuGetPciIdentifiers)(h, out gpu.DeviceId, out gpu.SubSystemId, out rev, out ext) != 0) continue;
                IntPtr arch = Marshal.AllocHGlobal(16);
                try
                {
                    Marshal.Copy(new byte[16], 0, arch, 16);
                    Marshal.WriteInt32(arch, 16 | (2 << 16));
                    if (Fn<FnPtr>(GpuGetArchInfo)(h, arch) == 0)
                    {
                        gpu.ArchitectureId = (uint)Marshal.ReadInt32(arch, 4);
                        gpu.ImplementationId = (uint)Marshal.ReadInt32(arch, 8);
                        gpu.RevisionId = (uint)Marshal.ReadInt32(arch, 12);
                    }
                }
                finally { Marshal.FreeHGlobal(arch); }
                Fn<FnUint>(GpuGetBusId)(h, out gpu.Bus);
                Fn<FnUint>(GpuGetBusSlotId)(h, out gpu.Slot);
                Fn<FnUint>(GpuGetFrameBufferSize)(h, out gpu.FrameBufferKb);
                var name = new StringBuilder(64);
                Fn<FnName>(GpuGetFullName)(h, name);
                gpu.Name = name.ToString();
                list.Add(gpu);
            }
            return list;
        }

        // ------------------------------------------------------------------------------------ driver profiles

        static IntPtr Zeroed(int size)
        {
            IntPtr p = Marshal.AllocHGlobal(size);
            Marshal.Copy(new byte[size], 0, p, size);
            return p;
        }

        static IntPtr Versioned(int size)
        {
            IntPtr p = Zeroed(size);
            Marshal.WriteInt32(p, size | (1 << 16));
            return p;
        }

        static void PutString(IntPtr p, int offset, string text)
        {
            byte[] bytes = Encoding.Unicode.GetBytes(text + "\0");
            if (bytes.Length > 4096) throw new ArgumentException("Text too long for an NVAPI string.");
            Marshal.Copy(bytes, 0, p + offset, bytes.Length);
        }

        IntPtr OpenSession()
        {
            IntPtr session;
            Check(Fn<FnCreateSession>(DrsCreateSession)(out session), "DRS_CreateSession");
            try { Check(Fn<FnSession>(DrsLoadSettings)(session), "DRS_LoadSettings"); }
            catch { Fn<FnSession>(DrsDestroySession)(session); throw; }
            return session;
        }

        public string ReadOpenGlGpu(string playerPath)
        {
            if (!Available) return null;
            IntPtr session = OpenSession();
            IntPtr app = IntPtr.Zero, setting = IntPtr.Zero;
            try
            {
                app = Versioned(ApplicationSize);
                IntPtr profile;
                // The FULL path finds the folder-qualified "BlueStacks" profile the driver applies; the bare name finds "BlueStacks X".
                if (Fn<FnFindApp>(DrsFindApplicationByName)(session, playerPath, out profile, app) != 0) return null;
                setting = Versioned(SettingSize);
                int r = Fn<FnGetSetting>(DrsGetSetting)(session, profile, PreferredOpenGlGpuSetting, setting);
                if (r == SettingNotFound) return null;
                Check(r, "DRS_GetSetting");
                if (Marshal.ReadInt32(setting, SettingTypeOffset) != StringSettingType) return null;
                return Marshal.PtrToStringUni(setting + SettingCurrentValueOffset);
            }
            finally
            {
                if (app != IntPtr.Zero) Marshal.FreeHGlobal(app);
                if (setting != IntPtr.Zero) Marshal.FreeHGlobal(setting);
                Fn<FnSession>(DrsDestroySession)(session);
            }
        }

        public void WriteOpenGlGpu(string playerPath, string value)
        {
            if (!Available) throw new InvalidOperationException(problem);
            IntPtr session = OpenSession();
            var allocated = new List<IntPtr>();
            try
            {
                IntPtr app = Versioned(ApplicationSize); allocated.Add(app);
                IntPtr profile;
                if (Fn<FnFindApp>(DrsFindApplicationByName)(session, playerPath, out profile, app) != 0)
                {
                    // No profile covers the player: use (or create) our own and add the program to it.
                    if (Fn<FnFindProfile>(DrsFindProfileByName)(session, FallbackProfileName, out profile) != 0)
                    {
                        IntPtr info = Versioned(ProfileSize); allocated.Add(info);
                        PutString(info, 4, FallbackProfileName);
                        Check(Fn<FnCreateProfile>(DrsCreateProfile)(session, info, out profile), "DRS_CreateProfile");
                    }
                    IntPtr created = Versioned(ApplicationSize); allocated.Add(created);
                    PutString(created, 8, "hd-player.exe");
                    PutString(created, 8 + 4096, "BlueStacks");
                    Check(Fn<FnCreateApp>(DrsCreateApplication)(session, profile, created), "DRS_CreateApplication");
                }
                IntPtr setting = Versioned(SettingSize); allocated.Add(setting);
                Marshal.WriteInt32(setting, SettingIdOffset, unchecked((int)PreferredOpenGlGpuSetting));
                Marshal.WriteInt32(setting, SettingTypeOffset, StringSettingType);
                PutString(setting, SettingCurrentValueOffset, value);
                Check(Fn<FnSetSetting>(DrsSetSetting)(session, profile, setting), "DRS_SetSetting");
                Check(Fn<FnSession>(DrsSaveSettings)(session), "DRS_SaveSettings");
            }
            finally
            {
                foreach (IntPtr p in allocated) Marshal.FreeHGlobal(p);
                Fn<FnSession>(DrsDestroySession)(session);
            }
        }
    }
}
