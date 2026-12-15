#define NOMINMAX
#include <windows.h>
#include <d3d12.h>
#include <dxgi1_6.h>
#include <wrl/client.h>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <cwchar>
#include <filesystem>
#include <fstream>
#include <vector>

#pragma comment(lib, "d3d12.lib")
#pragma comment(lib, "dxgi.lib")

using Microsoft::WRL::ComPtr;
constexpr UINT elements = 4096;
constexpr UINT bytes = elements * sizeof(uint32_t);

static void check(HRESULT hr, const char* what) {
    if (FAILED(hr)) {
        std::fprintf(stderr, "%s failed: HRESULT=0x%08lx\n", what, static_cast<unsigned long>(hr));
        throw hr;
    }
}
#define HR(op) check((op), #op)

static ComPtr<ID3D12Device> deviceForProbe() {
    ComPtr<IDXGIFactory1> factory;
    HR(CreateDXGIFactory1(IID_PPV_ARGS(&factory)));
    ComPtr<IDXGIAdapter1> preferred;
    DXGI_ADAPTER_DESC1 selected{};
    for (UINT i = 0;; ++i) {
        ComPtr<IDXGIAdapter1> candidate;
        HRESULT hr = factory->EnumAdapters1(i, &candidate);
        if (hr == DXGI_ERROR_NOT_FOUND) break;
        check(hr, "EnumAdapters1");
        DXGI_ADAPTER_DESC1 d{};
        HR(candidate->GetDesc1(&d));
        if (d.Flags & DXGI_ADAPTER_FLAG_SOFTWARE) continue;
        if (FAILED(D3D12CreateDevice(candidate.Get(), D3D_FEATURE_LEVEL_11_0, __uuidof(ID3D12Device), nullptr))) continue;
        if (!preferred || d.DedicatedVideoMemory > selected.DedicatedVideoMemory) {
            preferred = candidate;
            selected = d;
        }
    }
    if (!preferred) check(DXGI_ERROR_NOT_FOUND, "No D3D12 hardware adapter");
    std::printf("GPU: %ls (vendor=%04x device=%04x)\n", selected.Description, selected.VendorId, selected.DeviceId);
    ComPtr<ID3D12Device> device;
    HR(D3D12CreateDevice(preferred.Get(), D3D_FEATURE_LEVEL_11_0, IID_PPV_ARGS(&device)));
    return device;
}

static ComPtr<ID3D12Resource> buffer(ID3D12Device* device, D3D12_HEAP_TYPE type, D3D12_RESOURCE_STATES state) {
    D3D12_HEAP_PROPERTIES heap{};
    heap.Type = type;
    heap.CreationNodeMask = 1;
    heap.VisibleNodeMask = 1;
    D3D12_RESOURCE_DESC desc{};
    desc.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER;
    desc.Width = bytes;
    desc.Height = desc.DepthOrArraySize = desc.MipLevels = 1;
    desc.SampleDesc.Count = 1;
    desc.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
    if (type == D3D12_HEAP_TYPE_DEFAULT) desc.Flags = D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS;
    ComPtr<ID3D12Resource> result;
    HR(device->CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &desc, state, nullptr, IID_PPV_ARGS(&result)));
    return result;
}

static void transit(ID3D12GraphicsCommandList* cmd, ID3D12Resource* r,
                    D3D12_RESOURCE_STATES before, D3D12_RESOURCE_STATES after) {
    D3D12_RESOURCE_BARRIER barrier{};
    barrier.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
    barrier.Transition.pResource = r;
    barrier.Transition.Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;
    barrier.Transition.StateBefore = before;
    barrier.Transition.StateAfter = after;
    cmd->ResourceBarrier(1, &barrier);
}

static void run(const std::filesystem::path& input, const std::filesystem::path& output) {
    if (std::filesystem::exists(output) && std::filesystem::equivalent(input, output))
        check(E_INVALIDARG, "Input and output are identical");
    std::ifstream file(input, std::ios::binary | std::ios::ate);
    if (!file) check(HRESULT_FROM_WIN32(ERROR_OPEN_FAILED), "Open shader");
    const std::streamoff length = file.tellg();
    if (length <= 0 || length > 64 * 1024 * 1024) check(E_INVALIDARG, "Shader byte length");
    std::vector<char> dxil(static_cast<size_t>(length));
    file.seekg(0);
    if (!file.read(dxil.data(), length)) check(HRESULT_FROM_WIN32(ERROR_READ_FAULT), "Read shader");

    auto device = deviceForProbe();
    D3D12_ROOT_PARAMETER parameter{};
    parameter.ParameterType = D3D12_ROOT_PARAMETER_TYPE_UAV;
    parameter.Descriptor.ShaderRegister = 0;
    parameter.Descriptor.RegisterSpace = 0;
    parameter.ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL;
    D3D12_ROOT_SIGNATURE_DESC desc{};
    desc.NumParameters = 1;
    desc.pParameters = &parameter;
    ComPtr<ID3DBlob> serialized, errors;
    const HRESULT sig = D3D12SerializeRootSignature(&desc, D3D_ROOT_SIGNATURE_VERSION_1, &serialized, &errors);
    if (FAILED(sig) && errors) std::fwrite(errors->GetBufferPointer(), 1, errors->GetBufferSize(), stderr);
    check(sig, "Serialize root signature");
    ComPtr<ID3D12RootSignature> root;
    HR(device->CreateRootSignature(0, serialized->GetBufferPointer(), serialized->GetBufferSize(), IID_PPV_ARGS(&root)));
    D3D12_COMPUTE_PIPELINE_STATE_DESC pso{};
    pso.pRootSignature = root.Get();
    pso.CS = {dxil.data(), dxil.size()};
    ComPtr<ID3D12PipelineState> state;
    HR(device->CreateComputePipelineState(&pso, IID_PPV_ARGS(&state)));

    ComPtr<ID3D12CommandQueue> queue;
    ComPtr<ID3D12CommandAllocator> alloc;
    ComPtr<ID3D12GraphicsCommandList> cmd;
    ComPtr<ID3D12Fence> fence;
    D3D12_COMMAND_QUEUE_DESC q{};
    q.Type = D3D12_COMMAND_LIST_TYPE_DIRECT;
    HR(device->CreateCommandQueue(&q, IID_PPV_ARGS(&queue)));
    HR(device->CreateCommandAllocator(q.Type, IID_PPV_ARGS(&alloc)));
    HR(device->CreateCommandList(0, q.Type, alloc.Get(), state.Get(), IID_PPV_ARGS(&cmd)));
    HR(device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(&fence)));

    auto gpu = buffer(device.Get(), D3D12_HEAP_TYPE_DEFAULT, D3D12_RESOURCE_STATE_COPY_DEST);
    auto init = buffer(device.Get(), D3D12_HEAP_TYPE_UPLOAD, D3D12_RESOURCE_STATE_GENERIC_READ);
    auto read = buffer(device.Get(), D3D12_HEAP_TYPE_READBACK, D3D12_RESOURCE_STATE_COPY_DEST);
    D3D12_RANGE empty{0, 0}, all{0, bytes};
    void* p = nullptr;
    HR(init->Map(0, &empty, &p));
    std::memset(p, 0, bytes);
    init->Unmap(0, &all);

    cmd->CopyBufferRegion(gpu.Get(), 0, init.Get(), 0, bytes);
    transit(cmd.Get(), gpu.Get(), D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
    cmd->SetComputeRootSignature(root.Get());
    cmd->SetComputeRootUnorderedAccessView(0, gpu->GetGPUVirtualAddress());
    cmd->Dispatch(64, 1, 1);
    transit(cmd.Get(), gpu.Get(), D3D12_RESOURCE_STATE_UNORDERED_ACCESS, D3D12_RESOURCE_STATE_COPY_SOURCE);
    cmd->CopyBufferRegion(read.Get(), 0, gpu.Get(), 0, bytes);
    HR(cmd->Close());
    ID3D12CommandList* commands[] = {cmd.Get()};
    queue->ExecuteCommandLists(1, commands);
    HR(queue->Signal(fence.Get(), 1));
    // Passing a null event blocks until the GPU fence reaches the requested value.
    HR(fence->SetEventOnCompletion(1, nullptr));
    HR(device->GetDeviceRemovedReason());
    if (fence->GetCompletedValue() != 1) check(E_FAIL, "Fence did not complete");

    std::vector<uint32_t> results(elements);
    HR(read->Map(0, &all, &p));
    std::memcpy(results.data(), p, bytes);
    read->Unmap(0, &empty);
    std::ofstream out(output, std::ios::binary | std::ios::trunc);
    if (!out) check(HRESULT_FROM_WIN32(ERROR_OPEN_FAILED), "Open result file");
    out.write(reinterpret_cast<const char*>(results.data()), bytes);
    out.close();
    if (!out) check(HRESULT_FROM_WIN32(ERROR_WRITE_FAULT), "Write result file");
    std::printf("OK: %u uint32, %u bytes\n", elements, bytes);
}

int wmain(int argc, wchar_t** argv) {
    if (argc != 3) {
        std::fprintf(stderr, "Usage: runner.exe <probe.dxil> <out.bin>\n");
        return 2;
    }
    try {
        run(argv[1], argv[2]);
        return 0;
    } catch (HRESULT) {
        return 1;
    } catch (const std::exception& ex) {
        std::fprintf(stderr, "HRESULT=0x%08lx: %s\n", static_cast<unsigned long>(E_FAIL), ex.what());
        return 1;
    }
}
