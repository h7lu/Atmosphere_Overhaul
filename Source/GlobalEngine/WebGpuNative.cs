using System.Runtime.InteropServices;

namespace AtmosphereOverhaul.Simulation.Global.V2.WebGpu
{

    internal static unsafe class WebGpuNative
    {

        [StructLayout(LayoutKind.Sequential)] internal struct ChainedStruct { public IntPtr Next; public uint SType; }
        [StructLayout(LayoutKind.Sequential)] internal struct InstanceDescriptor { public IntPtr NextInChain; }
        [StructLayout(LayoutKind.Sequential)] internal struct RequestAdapterOptions
        { public IntPtr NextInChain; public IntPtr CompatibleSurface; public uint PowerPreference; public uint BackendType; public uint ForceFallbackAdapter; }
        [StructLayout(LayoutKind.Sequential)] internal struct AdapterProperties
        {
            public IntPtr NextInChain; public uint VendorID; public IntPtr VendorName; public IntPtr Architecture; public uint DeviceID;
            public IntPtr Name; public IntPtr DriverDescription; public uint AdapterType; public uint BackendType;
        }
        [StructLayout(LayoutKind.Sequential)] internal struct Limits
        {
            public uint MaxTextureDimension1D, MaxTextureDimension2D, MaxTextureDimension3D, MaxTextureArrayLayers, MaxBindGroups,
                MaxBindGroupsPlusVertexBuffers, MaxBindingsPerBindGroup, MaxDynamicUniformBuffersPerPipelineLayout,
                MaxDynamicStorageBuffersPerPipelineLayout, MaxSampledTexturesPerShaderStage, MaxSamplersPerShaderStage,
                MaxStorageBuffersPerShaderStage, MaxStorageTexturesPerShaderStage, MaxUniformBuffersPerShaderStage;
            public ulong MaxUniformBufferBindingSize, MaxStorageBufferBindingSize;
            public uint MinUniformBufferOffsetAlignment, MinStorageBufferOffsetAlignment, MaxVertexBuffers;
            public ulong MaxBufferSize;
            public uint MaxVertexAttributes, MaxVertexBufferArrayStride, MaxInterStageShaderComponents, MaxInterStageShaderVariables,
                MaxColorAttachments, MaxColorAttachmentBytesPerSample, MaxComputeWorkgroupStorageSize, MaxComputeInvocationsPerWorkgroup,
                MaxComputeWorkgroupSizeX, MaxComputeWorkgroupSizeY, MaxComputeWorkgroupSizeZ, MaxComputeWorkgroupsPerDimension;
        }
        [StructLayout(LayoutKind.Sequential)] internal struct SupportedLimits { public IntPtr NextInChain; public Limits Limits; }
        [StructLayout(LayoutKind.Sequential)] internal struct RequiredLimits { public IntPtr NextInChain; public Limits Limits; }
        [StructLayout(LayoutKind.Sequential)] internal struct QueueDescriptor { public IntPtr NextInChain; public IntPtr Label; }
        [StructLayout(LayoutKind.Sequential)] internal struct DeviceDescriptor
        {
            public IntPtr NextInChain; public IntPtr Label; public UIntPtr RequiredFeatureCount; public IntPtr RequiredFeatures;
            public IntPtr RequiredLimits; public QueueDescriptor DefaultQueue; public IntPtr DeviceLostCallback; public IntPtr DeviceLostUserdata;
        }
        [StructLayout(LayoutKind.Sequential)] internal struct BufferDescriptor
        { public IntPtr NextInChain; public IntPtr Label; public uint Usage; public ulong Size; public uint MappedAtCreation; }
        [StructLayout(LayoutKind.Sequential)] internal struct ShaderModuleDescriptor
        { public IntPtr NextInChain; public IntPtr Label; public UIntPtr HintCount; public IntPtr Hints; }
        [StructLayout(LayoutKind.Sequential)] internal struct ShaderModuleWGSLDescriptor { public ChainedStruct Chain; public IntPtr Code; }
        [StructLayout(LayoutKind.Sequential)] internal struct BufferBindingLayout
        { public IntPtr NextInChain; public uint Type; public uint HasDynamicOffset; public ulong MinBindingSize; }
        [StructLayout(LayoutKind.Sequential)] internal struct SamplerBindingLayout { public IntPtr NextInChain; public uint Type; }
        [StructLayout(LayoutKind.Sequential)] internal struct TextureBindingLayout
        { public IntPtr NextInChain; public uint SampleType; public uint ViewDimension; public uint Multisampled; }
        [StructLayout(LayoutKind.Sequential)] internal struct StorageTextureBindingLayout
        { public IntPtr NextInChain; public uint Access; public uint Format; public uint ViewDimension; }
        [StructLayout(LayoutKind.Sequential)] internal struct BindGroupLayoutEntry
        {
            public IntPtr NextInChain; public uint Binding; public uint Visibility; public BufferBindingLayout Buffer;
            public SamplerBindingLayout Sampler; public TextureBindingLayout Texture; public StorageTextureBindingLayout StorageTexture;
        }
        [StructLayout(LayoutKind.Sequential)] internal struct BindGroupLayoutDescriptor
        { public IntPtr NextInChain; public IntPtr Label; public UIntPtr EntryCount; public IntPtr Entries; }
        [StructLayout(LayoutKind.Sequential)] internal struct BindGroupEntry
        {
            public IntPtr NextInChain; public uint Binding; public IntPtr Buffer; public ulong Offset; public ulong Size;
            public IntPtr Sampler; public IntPtr TextureView;
        }
        [StructLayout(LayoutKind.Sequential)] internal struct BindGroupDescriptor
        { public IntPtr NextInChain; public IntPtr Label; public IntPtr Layout; public UIntPtr EntryCount; public IntPtr Entries; }
        [StructLayout(LayoutKind.Sequential)] internal struct PipelineLayoutDescriptor
        { public IntPtr NextInChain; public IntPtr Label; public UIntPtr BindGroupLayoutCount; public IntPtr BindGroupLayouts; }
        [StructLayout(LayoutKind.Sequential)] internal struct ProgrammableStageDescriptor
        { public IntPtr NextInChain; public IntPtr Module; public IntPtr EntryPoint; public UIntPtr ConstantCount; public IntPtr Constants; }
        [StructLayout(LayoutKind.Sequential)] internal struct ComputePipelineDescriptor
        { public IntPtr NextInChain; public IntPtr Label; public IntPtr Layout; public ProgrammableStageDescriptor Compute; }
        [StructLayout(LayoutKind.Sequential)] internal struct CommandEncoderDescriptor { public IntPtr NextInChain; public IntPtr Label; }
        [StructLayout(LayoutKind.Sequential)] internal struct ComputePassDescriptor { public IntPtr NextInChain; public IntPtr Label; public IntPtr TimestampWrites; }
        [StructLayout(LayoutKind.Sequential)] internal struct CommandBufferDescriptor { public IntPtr NextInChain; public IntPtr Label; }

        internal const uint STypeShaderModuleWgsl = 6;
        internal const uint UsageMapRead = 1, UsageCopySrc = 4, UsageCopyDst = 8, UsageUniform = 64, UsageStorage = 128;
        internal const uint MapModeRead = 1, StageCompute = 4, PowerHighPerformance = 2;
        internal const uint BindingUniform = 1, BindingStorage = 2, BindingReadOnlyStorage = 3;
        internal const uint StatusSuccess = 0;
        internal const uint AdapterTypeCpu = 2;
        internal static string Platform => RuntimeInformation.OSDescription + " / " + RuntimeInformation.ProcessArchitecture;
        internal static readonly string[] BackendNames = { "Undefined", "Null", "WebGPU", "D3D11", "D3D12", "Metal", "Vulkan", "OpenGL", "OpenGLES" };

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void RequestCallback(uint status, IntPtr handle, IntPtr message, IntPtr userdata);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void BufferMapCallback(uint status, IntPtr userdata);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void ErrorCallback(uint type, IntPtr message, IntPtr userdata);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate IntPtr CreateInstanceFn(InstanceDescriptor* descriptor);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void InstanceRequestAdapterFn(IntPtr instance, RequestAdapterOptions* options, IntPtr callback, IntPtr userdata);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void AdapterGetPropertiesFn(IntPtr adapter, AdapterProperties* properties);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate uint AdapterGetLimitsFn(IntPtr adapter, SupportedLimits* limits);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void AdapterRequestDeviceFn(IntPtr adapter, DeviceDescriptor* descriptor, IntPtr callback, IntPtr userdata);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void DeviceSetUncapturedErrorCallbackFn(IntPtr device, IntPtr callback, IntPtr userdata);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate IntPtr HandleFn(IntPtr handle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void ReleaseFn(IntPtr handle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate IntPtr DeviceCreateBufferFn(IntPtr device, BufferDescriptor* descriptor);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void QueueWriteBufferFn(IntPtr queue, IntPtr buffer, ulong offset, void* data, UIntPtr size);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate IntPtr DeviceCreateShaderModuleFn(IntPtr device, ShaderModuleDescriptor* descriptor);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate IntPtr DeviceCreateBindGroupLayoutFn(IntPtr device, BindGroupLayoutDescriptor* descriptor);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate IntPtr DeviceCreateBindGroupFn(IntPtr device, BindGroupDescriptor* descriptor);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate IntPtr DeviceCreatePipelineLayoutFn(IntPtr device, PipelineLayoutDescriptor* descriptor);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate IntPtr DeviceCreateComputePipelineFn(IntPtr device, ComputePipelineDescriptor* descriptor);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate IntPtr DeviceCreateCommandEncoderFn(IntPtr device, CommandEncoderDescriptor* descriptor);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void CommandEncoderCopyBufferToBufferFn(IntPtr encoder, IntPtr source, ulong sourceOffset, IntPtr destination, ulong destinationOffset, ulong size);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate IntPtr CommandEncoderFinishFn(IntPtr encoder, CommandBufferDescriptor* descriptor);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void QueueSubmitFn(IntPtr queue, UIntPtr count, IntPtr* commands);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void BufferMapAsyncFn(IntPtr buffer, uint mode, UIntPtr offset, UIntPtr size, IntPtr callback, IntPtr userdata);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void* BufferGetConstMappedRangeFn(IntPtr buffer, UIntPtr offset, UIntPtr size);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate uint DevicePollFn(IntPtr device, uint wait, IntPtr submissionIndex);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate IntPtr CommandEncoderBeginComputePassFn(IntPtr encoder, ComputePassDescriptor* descriptor);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void ComputePassSetPipelineFn(IntPtr pass, IntPtr pipeline);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void ComputePassSetBindGroupFn(IntPtr pass, uint index, IntPtr group, UIntPtr offsetCount, uint* offsets);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void ComputePassDispatchFn(IntPtr pass, uint x, uint y, uint z);

        internal static CreateInstanceFn CreateInstance;
        internal static InstanceRequestAdapterFn InstanceRequestAdapter;
        internal static AdapterGetPropertiesFn AdapterGetProperties;
        internal static AdapterGetLimitsFn AdapterGetLimits;
        internal static AdapterRequestDeviceFn AdapterRequestDevice;
        internal static DeviceSetUncapturedErrorCallbackFn DeviceSetUncapturedErrorCallback;
        internal static HandleFn DeviceGetQueue;
        internal static DeviceCreateBufferFn DeviceCreateBuffer;
        internal static QueueWriteBufferFn QueueWriteBuffer;
        internal static DeviceCreateShaderModuleFn DeviceCreateShaderModule;
        internal static DeviceCreateBindGroupLayoutFn DeviceCreateBindGroupLayout;
        internal static DeviceCreateBindGroupFn DeviceCreateBindGroup;
        internal static DeviceCreatePipelineLayoutFn DeviceCreatePipelineLayout;
        internal static DeviceCreateComputePipelineFn DeviceCreateComputePipeline;
        internal static DeviceCreateCommandEncoderFn DeviceCreateCommandEncoder;
        internal static CommandEncoderCopyBufferToBufferFn CommandEncoderCopyBufferToBuffer;
        internal static CommandEncoderFinishFn CommandEncoderFinish;
        internal static QueueSubmitFn QueueSubmit;
        internal static BufferMapAsyncFn BufferMapAsync;
        internal static BufferGetConstMappedRangeFn BufferGetConstMappedRange;
        internal static ReleaseFn BufferUnmap, BufferRelease, CommandBufferRelease, CommandEncoderRelease, ComputePassEncoderRelease,
            DeviceRelease, DeviceDestroy, AdapterRelease, InstanceRelease, ComputePassEncoderEnd;
        internal static DevicePollFn DevicePoll;
        internal static CommandEncoderBeginComputePassFn CommandEncoderBeginComputePass;
        internal static ComputePassSetPipelineFn ComputePassEncoderSetPipeline;
        internal static ComputePassSetBindGroupFn ComputePassEncoderSetBindGroup;
        internal static ComputePassDispatchFn ComputePassEncoderDispatchWorkgroups;

        internal static string LibraryPath { get; private set; }
        private static IntPtr module;
        private static readonly object gate = new object();

        internal static string ResolveLibrary(string nativeRoot)
        {
            string arch = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return Path.Combine(nativeRoot, "win-" + arch, "wgpu_native.dll");
            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) return Path.Combine(nativeRoot, "osx-" + arch, "libwgpu_native.dylib");
            return Path.Combine(nativeRoot, "linux-" + arch, "libwgpu_native.so");
        }

        internal static void Load(string libraryPath)
        {
            lock (gate)
            {
                if (module != IntPtr.Zero) return;
                if (!File.Exists(libraryPath)) throw new FileNotFoundException("wgpu-native library missing: " + libraryPath);
                if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) CheckMacMinimumVersion(libraryPath);
                module = PlatformLoader.Open(libraryPath);
                LibraryPath = libraryPath;
                T F<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(PlatformLoader.Symbol(module, name));
                CreateInstance = F<CreateInstanceFn>("wgpuCreateInstance");
                InstanceRequestAdapter = F<InstanceRequestAdapterFn>("wgpuInstanceRequestAdapter");
                AdapterGetProperties = F<AdapterGetPropertiesFn>("wgpuAdapterGetProperties");
                AdapterGetLimits = F<AdapterGetLimitsFn>("wgpuAdapterGetLimits");
                AdapterRequestDevice = F<AdapterRequestDeviceFn>("wgpuAdapterRequestDevice");
                DeviceSetUncapturedErrorCallback = F<DeviceSetUncapturedErrorCallbackFn>("wgpuDeviceSetUncapturedErrorCallback");
                DeviceGetQueue = F<HandleFn>("wgpuDeviceGetQueue");
                DeviceCreateBuffer = F<DeviceCreateBufferFn>("wgpuDeviceCreateBuffer");
                QueueWriteBuffer = F<QueueWriteBufferFn>("wgpuQueueWriteBuffer");
                DeviceCreateShaderModule = F<DeviceCreateShaderModuleFn>("wgpuDeviceCreateShaderModule");
                DeviceCreateBindGroupLayout = F<DeviceCreateBindGroupLayoutFn>("wgpuDeviceCreateBindGroupLayout");
                DeviceCreateBindGroup = F<DeviceCreateBindGroupFn>("wgpuDeviceCreateBindGroup");
                DeviceCreatePipelineLayout = F<DeviceCreatePipelineLayoutFn>("wgpuDeviceCreatePipelineLayout");
                DeviceCreateComputePipeline = F<DeviceCreateComputePipelineFn>("wgpuDeviceCreateComputePipeline");
                DeviceCreateCommandEncoder = F<DeviceCreateCommandEncoderFn>("wgpuDeviceCreateCommandEncoder");
                CommandEncoderCopyBufferToBuffer = F<CommandEncoderCopyBufferToBufferFn>("wgpuCommandEncoderCopyBufferToBuffer");
                CommandEncoderFinish = F<CommandEncoderFinishFn>("wgpuCommandEncoderFinish");
                QueueSubmit = F<QueueSubmitFn>("wgpuQueueSubmit");
                BufferMapAsync = F<BufferMapAsyncFn>("wgpuBufferMapAsync");
                BufferGetConstMappedRange = F<BufferGetConstMappedRangeFn>("wgpuBufferGetConstMappedRange");
                BufferUnmap = F<ReleaseFn>("wgpuBufferUnmap");
                BufferRelease = F<ReleaseFn>("wgpuBufferRelease");
                CommandBufferRelease = F<ReleaseFn>("wgpuCommandBufferRelease");
                CommandEncoderRelease = F<ReleaseFn>("wgpuCommandEncoderRelease");
                ComputePassEncoderRelease = F<ReleaseFn>("wgpuComputePassEncoderRelease");
                ComputePassEncoderEnd = F<ReleaseFn>("wgpuComputePassEncoderEnd");
                DeviceRelease = F<ReleaseFn>("wgpuDeviceRelease");
                DeviceDestroy = F<ReleaseFn>("wgpuDeviceDestroy");
                AdapterRelease = F<ReleaseFn>("wgpuAdapterRelease");
                InstanceRelease = F<ReleaseFn>("wgpuInstanceRelease");
                DevicePoll = F<DevicePollFn>("wgpuDevicePoll");
                CommandEncoderBeginComputePass = F<CommandEncoderBeginComputePassFn>("wgpuCommandEncoderBeginComputePass");
                ComputePassEncoderSetPipeline = F<ComputePassSetPipelineFn>("wgpuComputePassEncoderSetPipeline");
                ComputePassEncoderSetBindGroup = F<ComputePassSetBindGroupFn>("wgpuComputePassEncoderSetBindGroup");
                ComputePassEncoderDispatchWorkgroups = F<ComputePassDispatchFn>("wgpuComputePassEncoderDispatchWorkgroups");
            }
        }

        private static void CheckMacMinimumVersion(string libraryPath)
        {
            Version required = MachOMinimumMacOS(libraryPath), running = RunningMacOS();
            if (required == null || running == null || running >= required) return;
            throw new InvalidOperationException("the GPU climate engine needs macOS " + required.Major + "." + required.Minor
                + " or newer; this Mac runs macOS " + running.Major + "." + running.Minor);
        }

        private static Version MachOMinimumMacOS(string path)
        {
            try
            {
                byte[] head = new byte[65536];
                int read;
                using (var stream = File.OpenRead(path)) read = stream.Read(head, 0, head.Length);
                if (read < 32 || BitConverter.ToUInt32(head, 0) != 0xFEEDFACF) return null;
                int commands = BitConverter.ToInt32(head, 16), offset = 32;
                for (int i = 0; i < commands && offset + 16 <= read; i++)
                {
                    uint command = BitConverter.ToUInt32(head, offset), size = BitConverter.ToUInt32(head, offset + 4);
                    uint packed = command == 0x32 ? BitConverter.ToUInt32(head, offset + 12)
                        : command == 0x24 ? BitConverter.ToUInt32(head, offset + 8) : 0;
                    if (packed != 0) return new Version((int)(packed >> 16), (int)((packed >> 8) & 0xFF));
                    if (size == 0) break;
                    offset += (int)size;
                }
            }
            catch (IOException) { }
            return null;
        }

        private static Version RunningMacOS()
        {
            string text = RuntimeInformation.OSDescription ?? string.Empty;
            int at = text.IndexOf("Darwin ", StringComparison.Ordinal);
            if (at < 0) return null;
            int start = at + 7, end = start;
            while (end < text.Length && char.IsDigit(text[end])) end++;
            if (end == start || !int.TryParse(text.Substring(start, end - start), out int darwin)) return null;
            return darwin >= 25 ? new Version(darwin + 1, 0) : darwin >= 20 ? new Version(darwin - 9, 0) : new Version(10, darwin - 4);
        }

        private static class PlatformLoader
        {
            [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "LoadLibraryExW")]
            private static extern IntPtr WinLoad(string path, IntPtr file, uint flags);
            [DllImport("kernel32", CharSet = CharSet.Ansi, EntryPoint = "GetProcAddress")]
            private static extern IntPtr WinSymbol(IntPtr module, string name);
            [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "dlopen")] private static extern IntPtr MacOpen(string path, int flags);
            [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "dlsym")] private static extern IntPtr MacSymbol(IntPtr module, string name);
            [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "dlerror")] private static extern IntPtr MacError();
            [DllImport("libdl.so.2", EntryPoint = "dlopen")] private static extern IntPtr LinuxOpen(string path, int flags);
            [DllImport("libdl.so.2", EntryPoint = "dlsym")] private static extern IntPtr LinuxSymbol(IntPtr module, string name);
            [DllImport("libdl.so.2", EntryPoint = "dlerror")] private static extern IntPtr LinuxError();
            private const int RtldNow = 2;

            internal static IntPtr Open(string path)
            {
                IntPtr handle;
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                {

                    handle = WinLoad(path, IntPtr.Zero, 0x1100);
                    if (handle == IntPtr.Zero) throw new InvalidOperationException("wgpu-native load failed (" + Marshal.GetLastWin32Error() + "): " + path);
                    return handle;
                }
                bool mac = RuntimeInformation.IsOSPlatform(OSPlatform.OSX);
                handle = mac ? MacOpen(path, RtldNow) : LinuxOpen(path, RtldNow);
                if (handle == IntPtr.Zero)
                    throw new InvalidOperationException("wgpu-native load failed: " + Marshal.PtrToStringAnsi(mac ? MacError() : LinuxError()) + " (" + path + ")");
                return handle;
            }

            internal static IntPtr Symbol(IntPtr handle, string name)
            {
                IntPtr p = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? WinSymbol(handle, name)
                    : RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? MacSymbol(handle, name) : LinuxSymbol(handle, name);
                if (p == IntPtr.Zero) throw new InvalidOperationException("wgpu-native export missing: " + name);
                return p;
            }
        }
    }
}
