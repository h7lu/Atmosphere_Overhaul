using System.Runtime.InteropServices;
using System.Text;
using static AtmosphereOverhaul.Simulation.Global.V2.WebGpu.WebGpuNative;

namespace AtmosphereOverhaul.Simulation.Global.V2.WebGpu
{

    internal sealed unsafe class WebGpuContext : IDisposable
    {
        internal IntPtr Device, Queue;
        private IntPtr instance, adapter;
        internal string Description = "";
        internal const int ParameterBlockBytes = 256;
        private static string lastError;

        private static readonly RequestCallback adapterCallback = (status, handle, message, user) =>
        { if (status == StatusSuccess) requested = handle; else requestMessage = Marshal.PtrToStringAnsi(message); };
        private static readonly RequestCallback deviceCallback = (status, handle, message, user) =>
        { if (status == StatusSuccess) requested = handle; else requestMessage = Marshal.PtrToStringAnsi(message); };
        private static readonly ErrorCallback errorCallback = (type, message, user) =>
        { lastError = "error type " + type + ": " + Marshal.PtrToStringAnsi(message); };
        private static readonly BufferMapCallback mapCallback = (status, user) => { mapStatus = status; mapDone = true; };
        [ThreadStatic] private static IntPtr requested;
        [ThreadStatic] private static string requestMessage;
        [ThreadStatic] private static bool mapDone;
        [ThreadStatic] private static uint mapStatus;

        public WebGpuContext()
        {
            if (CreateInstance == null) throw new InvalidOperationException("wgpu-native is not loaded.");
            var instanceDescriptor = new InstanceDescriptor();
            instance = CreateInstance(&instanceDescriptor);
            if (instance == IntPtr.Zero) throw new InvalidOperationException("WebGPU instance creation failed.");
            var options = new RequestAdapterOptions { PowerPreference = PowerHighPerformance };
            requested = IntPtr.Zero; requestMessage = null;
            InstanceRequestAdapter(instance, &options, Marshal.GetFunctionPointerForDelegate(adapterCallback), IntPtr.Zero);
            if (requested == IntPtr.Zero) throw new InvalidOperationException("No WebGPU adapter: " + requestMessage);
            adapter = requested;
            AdapterProperties properties = default;
            AdapterGetProperties(adapter, &properties);
            string adapterName = Marshal.PtrToStringAnsi(properties.Name);

            if (properties.AdapterType == AdapterTypeCpu)
                throw new InvalidOperationException("Only a software (CPU) WebGPU adapter is available (" + adapterName
                    + "); a hardware GPU with Metal, Vulkan or Direct3D 12 is required.");
            SupportedLimits supported = default;
            AdapterGetLimits(adapter, &supported);

            var required = new RequiredLimits { Limits = supported.Limits };
            var deviceDescriptor = new DeviceDescriptor { RequiredLimits = (IntPtr)(&required) };
            requested = IntPtr.Zero; requestMessage = null;
            AdapterRequestDevice(adapter, &deviceDescriptor, Marshal.GetFunctionPointerForDelegate(deviceCallback), IntPtr.Zero);
            if (requested == IntPtr.Zero) throw new InvalidOperationException("WebGPU device creation failed: " + requestMessage);
            Device = requested;
            DeviceSetUncapturedErrorCallback(Device, Marshal.GetFunctionPointerForDelegate(errorCallback), IntPtr.Zero);
            Queue = DeviceGetQueue(Device);
            string backend = properties.BackendType < BackendNames.Length ? BackendNames[properties.BackendType] : properties.BackendType.ToString();
            string kind = properties.AdapterType == 0 ? "discrete" : properties.AdapterType == 1 ? "integrated" : "unknown-type";
            Description = adapterName + " (" + kind + "); backend=WebGPU-" + backend
                + "-FP32; maxStorageBinding=" + (supported.Limits.MaxStorageBufferBindingSize >> 20) + "MiB";
        }

        internal static void ThrowIfError(string what)
        {
            if (lastError == null) return;
            string message = lastError; lastError = null;
            throw new InvalidOperationException("WebGPU " + what + ": " + message);
        }

        internal IntPtr CreateBuffer(ulong bytes, uint usage)
        {
            bytes = Math.Max(16, (bytes + 3) & ~3UL);
            var descriptor = new BufferDescriptor { Size = bytes, Usage = usage };
            IntPtr buffer = DeviceCreateBuffer(Device, &descriptor);
            ThrowIfError("buffer creation");
            return buffer;
        }

        internal IntPtr CreateStorage(ulong bytes) => CreateBuffer(bytes, UsageStorage | UsageCopyDst | UsageCopySrc);

        internal void Write(IntPtr buffer, ulong offsetBytes, float[] data, int start = 0, int count = -1)
        { if (count < 0) count = data.Length - start; if (count > 0) fixed (float* p = &data[start]) QueueWriteBuffer(Queue, buffer, offsetBytes, p, (UIntPtr)(count * 4)); }
        internal void Write(IntPtr buffer, ulong offsetBytes, int[] data)
        { if (data.Length > 0) fixed (int* p = data) QueueWriteBuffer(Queue, buffer, offsetBytes, p, (UIntPtr)(data.Length * 4)); }
        internal void Write(IntPtr buffer, ulong offsetBytes, uint[] data)
        { if (data.Length > 0) fixed (uint* p = data) QueueWriteBuffer(Queue, buffer, offsetBytes, p, (UIntPtr)(data.Length * 4)); }
        internal void Write(IntPtr buffer, ulong offsetBytes, byte[] data, int start, int count)
        { if (count > 0) fixed (byte* p = &data[start]) QueueWriteBuffer(Queue, buffer, offsetBytes, p, (UIntPtr)count); }

        internal IntPtr CreateShader(string wgsl, string label)
        {
            byte[] code = Encoding.UTF8.GetBytes(wgsl + "\0");
            fixed (byte* p = code)
            {
                var wgslDescriptor = new ShaderModuleWGSLDescriptor { Chain = new ChainedStruct { SType = STypeShaderModuleWgsl }, Code = (IntPtr)p };
                var descriptor = new ShaderModuleDescriptor { NextInChain = (IntPtr)(&wgslDescriptor) };
                IntPtr module = DeviceCreateShaderModule(Device, &descriptor);
                ThrowIfError("shader " + label);
                return module;
            }
        }

        internal IntPtr CreateLayout(string bindings)
        {
            var entries = new BindGroupLayoutEntry[bindings.Length];
            for (int i = 0; i < bindings.Length; i++)
            {
                entries[i] = new BindGroupLayoutEntry { Binding = (uint)i, Visibility = StageCompute };
                entries[i].Buffer.Type = bindings[i] == 'r' ? BindingReadOnlyStorage : bindings[i] == 'w' ? BindingStorage : BindingUniform;
                entries[i].Buffer.HasDynamicOffset = bindings[i] == 'u' ? 1u : 0u;
                if (bindings[i] == 'u') entries[i].Buffer.MinBindingSize = ParameterBlockBytes;
            }
            fixed (BindGroupLayoutEntry* p = entries)
            {
                var descriptor = new BindGroupLayoutDescriptor { EntryCount = (UIntPtr)entries.Length, Entries = (IntPtr)p };
                IntPtr layout = DeviceCreateBindGroupLayout(Device, &descriptor);
                ThrowIfError("bind group layout");
                return layout;
            }
        }

        internal IntPtr CreateBindGroup(IntPtr layout, params (IntPtr buffer, ulong size)[] buffers)
        {
            var entries = new BindGroupEntry[buffers.Length];
            for (int i = 0; i < buffers.Length; i++)
                entries[i] = new BindGroupEntry { Binding = (uint)i, Buffer = buffers[i].buffer, Offset = 0, Size = buffers[i].size };
            fixed (BindGroupEntry* p = entries)
            {
                var descriptor = new BindGroupDescriptor { Layout = layout, EntryCount = (UIntPtr)entries.Length, Entries = (IntPtr)p };
                IntPtr group = DeviceCreateBindGroup(Device, &descriptor);
                ThrowIfError("bind group");
                return group;
            }
        }

        internal IntPtr CreatePipeline(IntPtr module, IntPtr layout, string entry)
        {
            IntPtr* layouts = stackalloc IntPtr[1]; layouts[0] = layout;
            var layoutDescriptor = new PipelineLayoutDescriptor { BindGroupLayoutCount = (UIntPtr)1, BindGroupLayouts = (IntPtr)layouts };
            IntPtr pipelineLayout = DeviceCreatePipelineLayout(Device, &layoutDescriptor);
            byte[] name = Encoding.ASCII.GetBytes(entry + "\0");
            fixed (byte* p = name)
            {
                var descriptor = new ComputePipelineDescriptor { Layout = pipelineLayout,
                    Compute = new ProgrammableStageDescriptor { Module = module, EntryPoint = (IntPtr)p } };
                IntPtr pipeline = DeviceCreateComputePipeline(Device, &descriptor);
                ThrowIfError("pipeline " + entry);
                return pipeline;
            }
        }

        internal void Read(IntPtr source, ulong offsetBytes, float[] target, int count = -1)
        {
            if (count < 0) count = target.Length;
            ulong bytes = (ulong)count * 4;
            IntPtr staging = CreateBuffer(bytes, UsageMapRead | UsageCopyDst);
            var encoderDescriptor = new CommandEncoderDescriptor();
            IntPtr encoder = DeviceCreateCommandEncoder(Device, &encoderDescriptor);
            CommandEncoderCopyBufferToBuffer(encoder, source, offsetBytes, staging, 0, bytes);
            Submit(encoder);
            mapDone = false; mapStatus = uint.MaxValue;
            BufferMapAsync(staging, MapModeRead, UIntPtr.Zero, (UIntPtr)bytes, Marshal.GetFunctionPointerForDelegate(mapCallback), IntPtr.Zero);
            while (!mapDone) DevicePoll(Device, 1, IntPtr.Zero);
            if (mapStatus != StatusSuccess) throw new InvalidOperationException("WebGPU map failed: status " + mapStatus);
            void* mapped = BufferGetConstMappedRange(staging, UIntPtr.Zero, (UIntPtr)bytes);
            fixed (float* p = target) Buffer.MemoryCopy(mapped, p, (long)target.Length * 4, (long)bytes);
            BufferUnmap(staging); BufferRelease(staging);
            ThrowIfError("readback");
        }

        internal void Submit(IntPtr encoder)
        {
            var descriptor = new CommandBufferDescriptor();
            IntPtr commands = CommandEncoderFinish(encoder, &descriptor);
            QueueSubmit(Queue, (UIntPtr)1, &commands);
            CommandBufferRelease(commands); CommandEncoderRelease(encoder);
            ThrowIfError("submit");
        }

        public void Dispose()
        {

            if (Device != IntPtr.Zero)
            {
                try { DevicePoll(Device, 1, IntPtr.Zero); } catch { }
                try { DeviceDestroy(Device); } catch { }
                DeviceRelease(Device); Device = IntPtr.Zero;
            }
            if (adapter != IntPtr.Zero) { AdapterRelease(adapter); adapter = IntPtr.Zero; }
            if (instance != IntPtr.Zero) { InstanceRelease(instance); instance = IntPtr.Zero; }
        }
    }

    internal sealed unsafe class DispatchBatch
    {
        private readonly WebGpuContext gpu;
        private readonly int capacity;
        private readonly byte[] blocks;
        private readonly List<(IntPtr pipeline, IntPtr group, uint groups, int block)> dispatches = new List<(IntPtr, IntPtr, uint, int)>();
        internal readonly IntPtr ParameterTable;

        internal DispatchBatch(WebGpuContext gpu, int capacity)
        {
            this.gpu = gpu; this.capacity = capacity;
            ParameterTable = gpu.CreateBuffer((ulong)capacity * WebGpuContext.ParameterBlockBytes, UsageUniform | UsageCopyDst);
            blocks = new byte[capacity * WebGpuContext.ParameterBlockBytes];
        }

        internal void Add<TParameters>(IntPtr pipeline, IntPtr group, uint elements, uint threads, TParameters parameters)
            where TParameters : unmanaged
        {
            if (dispatches.Count == capacity) Flush();
            int block = dispatches.Count;
            fixed (byte* p = &blocks[block * WebGpuContext.ParameterBlockBytes]) *(TParameters*)p = parameters;
            dispatches.Add((pipeline, group, (elements + threads - 1) / threads, block));
        }

        internal void Flush()
        {
            if (dispatches.Count == 0) return;
            gpu.Write(ParameterTable, 0, blocks, 0, dispatches.Count * WebGpuContext.ParameterBlockBytes);
            var encoderDescriptor = new CommandEncoderDescriptor();
            IntPtr encoder = DeviceCreateCommandEncoder(gpu.Device, &encoderDescriptor);
            var passDescriptor = new ComputePassDescriptor();
            IntPtr pass = CommandEncoderBeginComputePass(encoder, &passDescriptor);
            foreach (var d in dispatches)
            {
                uint offset = (uint)(d.block * WebGpuContext.ParameterBlockBytes);
                ComputePassEncoderSetPipeline(pass, d.pipeline);
                ComputePassEncoderSetBindGroup(pass, 0, d.group, (UIntPtr)1, &offset);
                ComputePassEncoderDispatchWorkgroups(pass, d.groups, 1, 1);
            }
            ComputePassEncoderEnd(pass); ComputePassEncoderRelease(pass);
            gpu.Submit(encoder);
            dispatches.Clear();
        }
    }
}
