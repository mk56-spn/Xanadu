// A pipeline farm's worker (pipeline_farm.h): a device of its own, with our device layer under it so pipelines are built
// as the app's are, and a loop that reads a job from stdin, builds it into its cache file and answers with the result.
// It ends when its input does: the app let it go, or is gone.

#define _GNU_SOURCE // dladdr
#include <vulkan/vulkan.h>
#include <dlfcn.h>
#include <fcntl.h>
#include <stdio.h>
#include <sys/file.h>
#include <unistd.h>
#include "pipeline_jobs.h"

static VkInstance instance;
static VkDevice device;
static PFN_vkGetInstanceProcAddr instance_proc;
static PFN_vkGetDeviceProcAddr device_proc;
static void (*cache_file)(const char *path);

#define INSTANCE(name) ((PFN_##name)instance_proc(instance, #name))
#define DEVICE(name) ((PFN_##name)device_proc(device, #name))

static int read_all(void *data, size_t size)
{
    uint8_t *at = data;
    while (size)
    {
        ssize_t got = read(0, at, size);
        if (got <= 0)
            return 0;
        at += got;
        size -= (size_t)got;
    }
    return 1;
}

/// The device the app draws with: the first discrete one, as SDL prefers, else the first.
static int start(void)
{
    // Only our layer, and none the desktop adds: overlays and frame counters have nothing to do here.
    setenv("VK_INSTANCE_LAYERS", "VK_LAYER_XANADU_device", 1);
    setenv("VK_LOADER_LAYERS_DISABLE", "~implicit~", 1);
    void *loader = dlopen("libvulkan.so.1", RTLD_NOW);
    if (!loader)
        return 0;
    instance_proc = (PFN_vkGetInstanceProcAddr)dlsym(loader, "vkGetInstanceProcAddr");
    VkApplicationInfo app = { .sType = VK_STRUCTURE_TYPE_APPLICATION_INFO, .apiVersion = VK_API_VERSION_1_4 };
    VkInstanceCreateInfo made = { .sType = VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO, .pApplicationInfo = &app };
    PFN_vkCreateInstance create = (PFN_vkCreateInstance)instance_proc(NULL, "vkCreateInstance");
    if (create(&made, NULL, &instance) != VK_SUCCESS)
        return 0;
    VkPhysicalDevice all[16], chosen = VK_NULL_HANDLE;
    uint32_t count = 16;
    if (INSTANCE(vkEnumeratePhysicalDevices)(instance, &count, all) < 0 || count == 0)
        return 0;
    chosen = all[0];
    for (uint32_t i = 0; i < count; i++)
    {
        VkPhysicalDeviceProperties properties;
        INSTANCE(vkGetPhysicalDeviceProperties)(all[i], &properties);
        if (properties.deviceType == VK_PHYSICAL_DEVICE_TYPE_DISCRETE_GPU)
        {
            chosen = all[i];
            break;
        }
    }
    float priority = 1.0f;
    VkDeviceQueueCreateInfo queue = { .sType = VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO, .queueCount = 1, .pQueuePriorities = &priority };
    VkDeviceCreateInfo info = { .sType = VK_STRUCTURE_TYPE_DEVICE_CREATE_INFO, .queueCreateInfoCount = 1, .pQueueCreateInfos = &queue };
    // One worker at a time: the driver makes one device in 50 ms and eight at once in a second, all of them at its end.
    // The kernel lets go of the lock of one that dies.
    int turn = open("/proc/self/exe", O_RDONLY | O_CLOEXEC);
    flock(turn, LOCK_EX);
    VkResult result = INSTANCE(vkCreateDevice)(chosen, &info, NULL, &device);
    close(turn);
    if (result != VK_SUCCESS)
        return 0;
    device_proc = INSTANCE(vkGetDeviceProcAddr);
    // The layer the loader opened: the same library, so the same path names this process's next pipeline file.
    void *layer = dlopen("libxanadu_device.so", RTLD_NOW | RTLD_NOLOAD);
    if (!layer)
    {
        Dl_info at;
        if (dladdr((void *)DEVICE(vkCreateComputePipelines), &at) && at.dli_fname)
            layer = dlopen(at.dli_fname, RTLD_NOW);
    }
    cache_file = layer ? (void (*)(const char *))dlsym(layer, "xdv_cache_file") : NULL;
    return cache_file != NULL;
}

static VkPipelineLayout read_layout(Bytes *job)
{
    VkDescriptorSetLayout sets[8];
    uint32_t count = (uint32_t)read_count(job);
    if (count > 8)
        return VK_NULL_HANDLE;
    for (uint32_t i = 0; i < count; i++)
    {
        VkDescriptorSetLayoutCreateInfo set = { .sType = VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO };
        set.flags = (VkDescriptorSetLayoutCreateFlags)read_count(job);
        set.pBindings = read_items(job, &set.bindingCount, sizeof *set.pBindings);
        if (job->bad || DEVICE(vkCreateDescriptorSetLayout)(device, &set, NULL, &sets[i]) != VK_SUCCESS)
            return VK_NULL_HANDLE;
    }
    VkPipelineLayoutCreateInfo info = { .sType = VK_STRUCTURE_TYPE_PIPELINE_LAYOUT_CREATE_INFO, .setLayoutCount = count, .pSetLayouts = sets };
    info.pPushConstantRanges = read_items(job, &info.pushConstantRangeCount, sizeof *info.pPushConstantRanges);
    VkPipelineLayout layout = VK_NULL_HANDLE;
    if (!job->bad)
        DEVICE(vkCreatePipelineLayout)(device, &info, NULL, &layout);
    return layout;
}

static VkRenderPass read_pass(Bytes *job)
{
    VkRenderPassCreateInfo info = { .sType = VK_STRUCTURE_TYPE_RENDER_PASS_CREATE_INFO, .subpassCount = 1 };
    info.flags = (VkRenderPassCreateFlags)read_count(job);
    info.pAttachments = read_items(job, &info.attachmentCount, sizeof *info.pAttachments);
    info.pDependencies = read_items(job, &info.dependencyCount, sizeof *info.pDependencies);
    VkSubpassDescription *s = read_bytes(job, sizeof *s);
    if (!s)
        return VK_NULL_HANDLE;
    uint32_t resolves, depths;
    s->pInputAttachments = read_items(job, &s->inputAttachmentCount, sizeof(VkAttachmentReference));
    s->pColorAttachments = read_items(job, &s->colorAttachmentCount, sizeof(VkAttachmentReference));
    s->pResolveAttachments = read_items(job, &resolves, sizeof(VkAttachmentReference));
    s->pDepthStencilAttachment = read_items(job, &depths, sizeof(VkAttachmentReference));
    s->pPreserveAttachments = read_items(job, &s->preserveAttachmentCount, sizeof(uint32_t));
    info.pSubpasses = s;
    VkRenderPass pass = VK_NULL_HANDLE;
    if (!job->bad)
        DEVICE(vkCreateRenderPass)(device, &info, NULL, &pass);
    return pass;
}

static int read_stage(Bytes *job, VkPipelineShaderStageCreateInfo *stage)
{
    VkPipelineShaderStageCreateInfo *read = read_bytes(job, sizeof *read);
    uint32_t length, size;
    const char *name = read_items(job, &length, 1);
    const uint32_t *code = read_items(job, &size, 1);
    if (job->bad)
        return 0;
    *stage = *read;
    stage->pName = name;
    VkShaderModuleCreateInfo info = { .sType = VK_STRUCTURE_TYPE_SHADER_MODULE_CREATE_INFO, .codeSize = size, .pCode = code };
    return DEVICE(vkCreateShaderModule)(device, &info, NULL, &stage->module) == VK_SUCCESS;
}

static VkResult build_compute(Bytes *job)
{
    VkComputePipelineCreateInfo info = { .sType = VK_STRUCTURE_TYPE_COMPUTE_PIPELINE_CREATE_INFO };
    info.flags = (VkPipelineCreateFlags)read_count(job);
    info.layout = read_layout(job);
    if (!info.layout || !read_stage(job, &info.stage))
        return VK_ERROR_UNKNOWN;
    VkPipeline pipeline;
    return DEVICE(vkCreateComputePipelines)(device, VK_NULL_HANDLE, 1, &info, NULL, &pipeline);
}

static VkResult build_graphics(Bytes *job)
{
    VkGraphicsPipelineCreateInfo info = { .sType = VK_STRUCTURE_TYPE_GRAPHICS_PIPELINE_CREATE_INFO };
    VkPipelineShaderStageCreateInfo stages[4];
    info.flags = (VkPipelineCreateFlags)read_count(job);
    info.layout = read_layout(job);
    info.renderPass = read_pass(job);
    info.stageCount = (uint32_t)read_count(job);
    if (!info.layout || !info.renderPass || info.stageCount > 4)
        return VK_ERROR_UNKNOWN;
    for (uint32_t i = 0; i < info.stageCount; i++)
        if (!read_stage(job, &stages[i]))
            return VK_ERROR_UNKNOWN;
    info.pStages = stages;
    VkPipelineVertexInputStateCreateInfo *input = read_bytes(job, sizeof *input);
    if (!input)
        return VK_ERROR_UNKNOWN;
    input->pVertexBindingDescriptions = read_items(job, &input->vertexBindingDescriptionCount, sizeof(VkVertexInputBindingDescription));
    input->pVertexAttributeDescriptions = read_items(job, &input->vertexAttributeDescriptionCount, sizeof(VkVertexInputAttributeDescription));
    info.pVertexInputState = input;
    info.pInputAssemblyState = read_bytes(job, sizeof *info.pInputAssemblyState);
    VkPipelineViewportStateCreateInfo *viewport = read_bytes(job, sizeof *viewport);
    uint32_t given;
    if (!viewport)
        return VK_ERROR_UNKNOWN;
    // Dynamic ones are counted but not given.
    viewport->pViewports = read_items(job, &given, sizeof(VkViewport));
    viewport->pScissors = read_items(job, &given, sizeof(VkRect2D));
    info.pViewportState = viewport;
    info.pRasterizationState = read_bytes(job, sizeof *info.pRasterizationState);
    VkPipelineMultisampleStateCreateInfo *samples = read_bytes(job, sizeof *samples);
    if (!samples)
        return VK_ERROR_UNKNOWN;
    samples->pSampleMask = read_items(job, &given, sizeof(VkSampleMask));
    info.pMultisampleState = samples;
    info.pDepthStencilState = read_bytes(job, sizeof *info.pDepthStencilState);
    VkPipelineColorBlendStateCreateInfo *blend = read_bytes(job, sizeof *blend);
    if (!blend)
        return VK_ERROR_UNKNOWN;
    blend->pAttachments = read_items(job, &blend->attachmentCount, sizeof(VkPipelineColorBlendAttachmentState));
    info.pColorBlendState = blend;
    VkPipelineDynamicStateCreateInfo *dynamic = read_bytes(job, sizeof *dynamic);
    if (!dynamic)
        return VK_ERROR_UNKNOWN;
    dynamic->pDynamicStates = read_items(job, &dynamic->dynamicStateCount, sizeof(VkDynamicState));
    info.pDynamicState = dynamic;
    if (job->bad)
        return VK_ERROR_UNKNOWN;
    VkPipeline pipeline;
    return DEVICE(vkCreateGraphicsPipelines)(device, VK_NULL_HANDLE, 1, &info, NULL, &pipeline);
}

int main(void)
{
    if (!start())
        return 1;
    Bytes job = {0};
    for (;;)
    {
        uint64_t size;
        if (!read_all(&size, sizeof size))
            break;
        if (size > job.room)
        {
            job.room = size * 2;
            free(job.data);
            job.data = malloc(job.room);
        }
        job.size = size;
        job.read = 0;
        job.bad = 0;
        if (!job.data || !read_all(job.data, size))
            break;
        uint64_t kind = read_count(&job);
        uint32_t length;
        const char *path = read_items(&job, &length, 1);
        int32_t result = VK_ERROR_UNKNOWN;
        if (!job.bad)
        {
            cache_file(path);
            result = kind == JOB_COMPUTE ? build_compute(&job) : build_graphics(&job);
        }
        if (write(0, &result, sizeof result) != sizeof result)
            break;
    }
    // The process's end gives back the device and all it made, quicker than taking it apart.
    _exit(0);
}
