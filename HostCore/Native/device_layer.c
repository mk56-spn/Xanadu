// Xanadu device layer: a Vulkan layer under SDL_GPU that gives the app the Vulkan SDL
// leaves out. SDL_GPU only exposes what every backend has; we are Vulkan only, so this
// sits between SDL and the driver and changes what SDL asks for:
//
//   vkCreateInstance   raises the API version to what the loader has, up to 1.4
//   vkCreateDevice     switches on every feature the device has (bar robustness and
//                      sparse memory) and the extensions in `extras`, with all their features
//   vkCreateBuffer     storage buffers get a GPU address (buffer device address), and so do
//                      transfer-only buffers (SDL's transfer buffers), for a shader to read
//                      the CPU's bytes in place
//   vkAllocateMemory   memory is allocated so buffers in it can have one
//   vkCmdDispatch …    a memory barrier first, once the app holds any address: SDL
//                      can't see what a shader reaches through a pointer, so it can't
//                      order those writes; this does (see `sync_before`)
//   vkCmdInsertDebugUtilsLabelEXT
//                      labels named "xdv:…" are commands to this layer and never reach
//                      the driver: "xdv:barrier", "xdv:barrier compute", "xdv:sync on", "xdv:sync off"
//   mesh shaders       SDL_GPU has none, so a "vertex" shader whose SPIR-V is a mesh entry
//                      point becomes one: its pipeline's stage is MESH (no vertex input),
//                      descriptor layouts open the vertex stage's bindings to mesh and task,
//                      barriers naming the vertex stage name them too, and vkCmdDraw /
//                      vkCmdDrawIndirect with a mesh pipeline bound draw mesh tasks
//                      (x = vertices, y = instances, z = 1; indirect reads x, y, z from the
//                      args as they are, so a mesh draw's first vertex is 1). A module that
//                      also has a task entry point (TaskEXT) gets a TASK stage too, from that
//                      entry; the draw's counts are then task workgroups.
//   generated commands compute pipelines are made indirect-bindable, and "xdv:generate most
//                      commands count p0 p1 …" (in a compute pass, after a dispatch SDL bound
//                      the set's descriptors with) runs up to `most` sequences the GPU wrote at
//                      address `commands`, each { uint pipeline; uint x, y, z } picking one of
//                      p0… and its workgroups; `count` is the address of how many (0: `most`).
//                      Its execution set, commands layout and preprocess buffer are made on
//                      first use and kept for that list of pipelines. A graphics/mesh draw is
//                      made once (xdv_draw_make: the same words, parsed and checked then) and
//                      each frame runs it by its id, "xdv:draw <id>", in a render pass.
//
// The app reaches it through the same .so (Spine/Device/DeviceLayer.cs): xdv_address turns
// an SDL_GPUBuffer into its GPU address, xdv_pipeline an SDL_GPUComputePipeline into its
// VkPipeline, xdv_report says what was switched on.
//
// xdv_address reads SDL's own structs (SDL 3.2's VulkanBufferContainer and VulkanBuffer)
// and checks what it read against the buffers this layer saw made, so a different SDL
// returns 0 rather than a wrong address.
//
// Enabled by the app setting VK_ADD_LAYER_PATH and VK_INSTANCE_LAYERS before SDL creates
// its instance; see DeviceLayer.Install.

#define _GNU_SOURCE // dladdr
#include <vulkan/vk_layer.h>
#include <pthread.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define EXPORT __attribute__((visibility("default")))
#define MAX_API VK_API_VERSION_1_4
#define BUFFERS (1 << 16)
#define REPORT 4096

typedef void *Key;
static Key key_of(const void *handle) { return *(void *const *)handle; }

static pthread_mutex_t lock = PTHREAD_MUTEX_INITIALIZER;

#include "pipeline_statistics.h"

// The pipeline farm (pipeline_farm.h) is told what the app's handles were made from.
static int farm_on(void);
static void farm_saw_layout(VkPipelineLayout layout, const VkPipelineLayoutCreateInfo *info);

/// Whether a pNext chain holds a struct of this type.
static int in_chain(const void *chain, VkStructureType type)
{
    for (const VkBaseInStructure *s = chain; s; s = s->pNext)
        if (s->sType == type)
            return 1;
    return 0;
}

// ---- instance ------------------------------------------------------------------

static struct
{
    Key key;
    VkInstance instance;
    uint32_t api;
    PFN_vkGetInstanceProcAddr next_gipa;
    PFN_vkDestroyInstance destroy_instance;
    PFN_vkGetPhysicalDeviceProperties physical_properties;
    PFN_vkGetPhysicalDeviceFeatures2 physical_features;
    PFN_vkGetPhysicalDeviceProperties2 physical_properties2;
    PFN_vkGetPhysicalDeviceMemoryProperties memory_properties;
    PFN_vkEnumerateDeviceExtensionProperties device_extensions;
} instance;

// ---- device --------------------------------------------------------------------

static struct
{
    Key key;
    VkDevice device;
    int addresses;   // bufferDeviceAddress is on
    int handed_out;  // the app holds an address: barriers go in
    int sync;        // "xdv:sync off" turns the automatic barriers off
    PFN_vkGetDeviceProcAddr next_gdpa;
    PFN_vkDestroyDevice destroy_device;
    PFN_vkCreateBuffer create_buffer;
    PFN_vkDestroyBuffer destroy_buffer;
    PFN_vkAllocateMemory allocate_memory;
    PFN_vkGetBufferDeviceAddress buffer_address;
    PFN_vkCmdPipelineBarrier cmd_barrier;
    PFN_vkCmdDispatch cmd_dispatch;
    PFN_vkCmdDispatchIndirect cmd_dispatch_indirect;
    PFN_vkCmdBeginRenderPass cmd_begin_render_pass;
    PFN_vkCmdCopyBuffer cmd_copy_buffer;
    PFN_vkCmdCopyBufferToImage cmd_copy_buffer_to_image;
    PFN_vkCmdInsertDebugUtilsLabelEXT cmd_insert_label;
    int mesh;        // mesh shaders are on
    PFN_vkCreateShaderModule create_shader_module;
    PFN_vkDestroyShaderModule destroy_shader_module;
    PFN_vkCreateGraphicsPipelines create_graphics_pipelines;
    PFN_vkDestroyPipeline destroy_pipeline;
    PFN_vkCreateDescriptorSetLayout create_set_layout;
    PFN_vkCmdBindPipeline cmd_bind_pipeline;
    PFN_vkCmdDraw cmd_draw;
    PFN_vkCmdDrawIndirect cmd_draw_indirect;
    PFN_vkCmdDrawMeshTasksEXT cmd_draw_mesh;
    PFN_vkCmdDrawMeshTasksIndirectEXT cmd_draw_mesh_indirect;
    int generated;   // device-generated commands are on, for compute
    int generated_graphics; // device-generated commands are on, for graphics draws
    VkPhysicalDevice physical;
    PFN_vkCreateComputePipelines create_compute_pipelines;
    PFN_vkCreatePipelineCache create_pipeline_cache;
    PFN_vkGetPipelineCacheData get_pipeline_cache_data;
    PFN_vkDestroyPipelineCache destroy_pipeline_cache;
    PFN_vkFreeMemory free_memory;
    PFN_vkGetBufferMemoryRequirements buffer_requirements;
    PFN_vkBindBufferMemory bind_buffer_memory;
    PFN_vkCreateIndirectExecutionSetEXT create_execution_set;
    PFN_vkDestroyIndirectExecutionSetEXT destroy_execution_set;
    PFN_vkUpdateIndirectExecutionSetPipelineEXT update_execution_set;
    PFN_vkCreateIndirectCommandsLayoutEXT create_commands_layout;
    PFN_vkDestroyIndirectCommandsLayoutEXT destroy_commands_layout;
    PFN_vkGetGeneratedCommandsMemoryRequirementsEXT generated_requirements;
    PFN_vkCmdExecuteGeneratedCommandsEXT cmd_execute_generated;
    int bindless;    // global descriptor-indexing set 4 is on
    VkDescriptorSetLayout empty_set_layout;
    VkDescriptorSetLayout bindless_set_layout;
    VkDescriptorPool bindless_pool;
    VkDescriptorSet bindless_set;
    VkSampler bindless_samplers[6];
    PFN_vkCreatePipelineLayout create_pipeline_layout;
    PFN_vkDestroyPipelineLayout destroy_pipeline_layout;
    PFN_vkCreateRenderPass create_render_pass;
    PFN_vkDestroyRenderPass destroy_render_pass;
    PFN_vkDestroyDescriptorSetLayout destroy_set_layout;
    PFN_vkCreateDescriptorPool create_descriptor_pool;
    PFN_vkDestroyDescriptorPool destroy_descriptor_pool;
    PFN_vkAllocateDescriptorSets allocate_descriptor_sets;
    PFN_vkUpdateDescriptorSets update_descriptor_sets;
    PFN_vkCmdBindDescriptorSets cmd_bind_descriptor_sets;
    PFN_vkCreateSampler create_sampler;
    PFN_vkDestroySampler destroy_sampler;
    PFN_vkCreateImage create_image;
    PFN_vkDestroyImage destroy_image;
    PFN_vkCreateImageView create_image_view;
    PFN_vkDestroyImageView destroy_image_view;
} device;

static char report[REPORT];

/// What a pipeline cache's header names this device and its driver by: vendor, device, UUID.
static unsigned char driver[24];

static void say(const char *format, const char *text)
{
    size_t used = strlen(report);
    if (used + 1 < REPORT)
        snprintf(report + used, REPORT - used, format, text);
}

// ---- buffers: every storage buffer SDL made, and its address once asked ---------

static struct { uint64_t buffer, address; } buffers[BUFFERS];
static const uint64_t GONE = 1;

static uint64_t *find_buffer(uint64_t buffer, int insert)
{
    uint32_t at = (uint32_t)((buffer * 0x9E3779B97F4A7C15ull) >> 48) & (BUFFERS - 1);
    uint64_t *gone = NULL;
    for (int i = 0; i < BUFFERS; i++, at = (at + 1) & (BUFFERS - 1))
    {
        if (buffers[at].buffer == buffer)
            return &buffers[at].address;
        if (buffers[at].buffer == GONE && !gone)
            gone = &buffers[at].address;
        if (buffers[at].buffer == 0)
        {
            if (!insert)
                return NULL;
            uint64_t *slot = gone ? gone : &buffers[at].address;
            slot[-1] = buffer;
            *slot = 0;
            return slot;
        }
    }
    if (insert && gone)
    {
        gone[-1] = buffer;
        *gone = 0;
        return gone;
    }
    return NULL;
}

static VKAPI_ATTR VkResult VKAPI_CALL CreateBuffer(VkDevice d, const VkBufferCreateInfo *info, const VkAllocationCallbacks *allocator, VkBuffer *out)
{
    VkBufferCreateInfo copy = *info;
    VkBufferUsageFlags transfer = VK_BUFFER_USAGE_TRANSFER_SRC_BIT | VK_BUFFER_USAGE_TRANSFER_DST_BIT;
    int storage = device.addresses && ((info->usage & VK_BUFFER_USAGE_STORAGE_BUFFER_BIT) || !(info->usage & ~transfer));
    if (storage)
        copy.usage |= VK_BUFFER_USAGE_SHADER_DEVICE_ADDRESS_BIT;
    VkResult result = device.create_buffer(d, &copy, allocator, out);
    if (result == VK_SUCCESS && storage)
    {
        pthread_mutex_lock(&lock);
        find_buffer((uint64_t)*out, 1);
        pthread_mutex_unlock(&lock);
    }
    return result;
}

static VKAPI_ATTR void VKAPI_CALL DestroyBuffer(VkDevice d, VkBuffer buffer, const VkAllocationCallbacks *allocator)
{
    pthread_mutex_lock(&lock);
    uint64_t *slot = buffer ? find_buffer((uint64_t)buffer, 0) : NULL;
    if (slot)
    {
        slot[-1] = GONE;
        *slot = 0;
    }
    pthread_mutex_unlock(&lock);
    device.destroy_buffer(d, buffer, allocator);
}

static VKAPI_ATTR VkResult VKAPI_CALL AllocateMemory(VkDevice d, const VkMemoryAllocateInfo *info, const VkAllocationCallbacks *allocator, VkDeviceMemory *out)
{
    if (!device.addresses)
        return device.allocate_memory(d, info, allocator, out);
    for (const VkBaseInStructure *s = info->pNext; s; s = s->pNext)
        if (s->sType == VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_FLAGS_INFO)
            return device.allocate_memory(d, info, allocator, out);
    VkMemoryAllocateFlagsInfo flags = {
        .sType = VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_FLAGS_INFO,
        .pNext = info->pNext,
        .flags = VK_MEMORY_ALLOCATE_DEVICE_ADDRESS_BIT,
    };
    VkMemoryAllocateInfo copy = *info;
    copy.pNext = &flags;
    return device.allocate_memory(d, &copy, allocator, out);
}

// ---- bindless: global descriptor set 4 (sampled images, static samplers, storage images) ----

#define BINDLESS_SET 4
#define BINDLESS_MAX 4096
#define BINDLESS_SAMPLERS 6
#define IMAGES 4096

typedef struct
{
    uint64_t image;
    VkFormat format;
    VkImageUsageFlags usage;
    uint32_t mip_levels;
    uint32_t array_layers;
    VkImageLayout layout;
    uint32_t sampled_slot;
    uint32_t storage_slot;
    uint32_t array_slot;
    VkImageView sampled_view;
    VkImageView storage_view;
    VkImageView array_view;
} ImageEntry;

static ImageEntry images_table[IMAGES];
static uint8_t sampled_used[BINDLESS_MAX];
static uint8_t storage_used[BINDLESS_MAX];
static uint8_t array_used[BINDLESS_MAX];
static uint32_t sampled_cursor = 1;
static uint32_t storage_cursor = 1;
static uint32_t array_cursor = 1;

static ImageEntry *find_image(uint64_t image, int insert)
{
    uint32_t at = (uint32_t)((image * 0x9E3779B97F4A7C15ull) >> 52) & (IMAGES - 1);
    ImageEntry *gone = NULL;
    for (int i = 0; i < IMAGES; i++, at = (at + 1) & (IMAGES - 1))
    {
        if (images_table[at].image == image)
            return &images_table[at];
        if (images_table[at].image == GONE && !gone)
            gone = &images_table[at];
        if (images_table[at].image == 0)
        {
            if (!insert)
                return NULL;
            ImageEntry *slot = gone ? gone : &images_table[at];
            memset(slot, 0, sizeof(*slot));
            slot->image = image;
            return slot;
        }
    }
    if (insert && gone)
    {
        memset(gone, 0, sizeof(*gone));
        gone->image = image;
        return gone;
    }
    return NULL;
}

static uint32_t alloc_bindless_slot(uint8_t *used, uint32_t *cursor)
{
    for (uint32_t i = 0; i < BINDLESS_MAX - 1; i++)
    {
        uint32_t idx = *cursor;
        *cursor = (idx + 1 < BINDLESS_MAX) ? idx + 1 : 1;
        if (!used[idx])
        {
            used[idx] = 1;
            return idx;
        }
    }
    return 0;
}

static VkImageAspectFlags aspect_for(VkFormat f)
{
    switch (f)
    {
    case VK_FORMAT_D16_UNORM:
    case VK_FORMAT_X8_D24_UNORM_PACK32:
    case VK_FORMAT_D32_SFLOAT:
    case VK_FORMAT_D16_UNORM_S8_UINT:
    case VK_FORMAT_D24_UNORM_S8_UINT:
    case VK_FORMAT_D32_SFLOAT_S8_UINT:
        return VK_IMAGE_ASPECT_DEPTH_BIT;
    default:
        return VK_IMAGE_ASPECT_COLOR_BIT;
    }
}

static int bindless_init(VkDevice d, int anisotropy)
{
    if (!device.create_set_layout || !device.destroy_set_layout || !device.create_descriptor_pool
        || !device.destroy_descriptor_pool || !device.allocate_descriptor_sets || !device.update_descriptor_sets
        || !device.cmd_bind_descriptor_sets || !device.create_pipeline_layout || !device.create_sampler
        || !device.destroy_sampler || !device.create_image_view || !device.destroy_image_view)
        return 0;

    VkDescriptorSetLayoutCreateInfo empty_info = {
        .sType = VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO,
    };
    if (device.create_set_layout(d, &empty_info, NULL, &device.empty_set_layout) != VK_SUCCESS)
        return 0;

    VkDescriptorSetLayoutBinding bindings[4] = {
        {
            .binding = 0,
            .descriptorType = VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE,
            .descriptorCount = BINDLESS_MAX,
            .stageFlags = VK_SHADER_STAGE_ALL,
        },
        {
            .binding = 1,
            .descriptorType = VK_DESCRIPTOR_TYPE_SAMPLER,
            .descriptorCount = 8,
            .stageFlags = VK_SHADER_STAGE_ALL,
        },
        {
            .binding = 2,
            .descriptorType = VK_DESCRIPTOR_TYPE_STORAGE_IMAGE,
            .descriptorCount = BINDLESS_MAX,
            .stageFlags = VK_SHADER_STAGE_ALL,
        },
        {
            .binding = 3,
            .descriptorType = VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE,
            .descriptorCount = BINDLESS_MAX,
            .stageFlags = VK_SHADER_STAGE_ALL,
        },
    };
    VkDescriptorBindingFlags binding_flags[4] = {
        VK_DESCRIPTOR_BINDING_UPDATE_AFTER_BIND_BIT | VK_DESCRIPTOR_BINDING_PARTIALLY_BOUND_BIT,
        VK_DESCRIPTOR_BINDING_UPDATE_AFTER_BIND_BIT | VK_DESCRIPTOR_BINDING_PARTIALLY_BOUND_BIT,
        VK_DESCRIPTOR_BINDING_UPDATE_AFTER_BIND_BIT | VK_DESCRIPTOR_BINDING_PARTIALLY_BOUND_BIT,
        VK_DESCRIPTOR_BINDING_UPDATE_AFTER_BIND_BIT | VK_DESCRIPTOR_BINDING_PARTIALLY_BOUND_BIT,
    };
    VkDescriptorSetLayoutBindingFlagsCreateInfo flags_info = {
        .sType = VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_BINDING_FLAGS_CREATE_INFO,
        .bindingCount = 4,
        .pBindingFlags = binding_flags,
    };
    VkDescriptorSetLayoutCreateInfo layout_info = {
        .sType = VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO,
        .pNext = &flags_info,
        .flags = VK_DESCRIPTOR_SET_LAYOUT_CREATE_UPDATE_AFTER_BIND_POOL_BIT,
        .bindingCount = 4,
        .pBindings = bindings,
    };
    if (device.create_set_layout(d, &layout_info, NULL, &device.bindless_set_layout) != VK_SUCCESS)
        return 0;

    VkDescriptorPoolSize sizes[3] = {
        { VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE, BINDLESS_MAX * 2 },
        { VK_DESCRIPTOR_TYPE_SAMPLER, 8 },
        { VK_DESCRIPTOR_TYPE_STORAGE_IMAGE, BINDLESS_MAX },
    };
    VkDescriptorPoolCreateInfo pool_info = {
        .sType = VK_STRUCTURE_TYPE_DESCRIPTOR_POOL_CREATE_INFO,
        .flags = VK_DESCRIPTOR_POOL_CREATE_UPDATE_AFTER_BIND_BIT,
        .maxSets = 1,
        .poolSizeCount = 3,
        .pPoolSizes = sizes,
    };
    if (device.create_descriptor_pool(d, &pool_info, NULL, &device.bindless_pool) != VK_SUCCESS)
        return 0;

    VkDescriptorSetAllocateInfo alloc_info = {
        .sType = VK_STRUCTURE_TYPE_DESCRIPTOR_SET_ALLOCATE_INFO,
        .descriptorPool = device.bindless_pool,
        .descriptorSetCount = 1,
        .pSetLayouts = &device.bindless_set_layout,
    };
    if (device.allocate_descriptor_sets(d, &alloc_info, &device.bindless_set) != VK_SUCCESS)
        return 0;

    // 6 static samplers at binding 1: 0=LinearClamp, 1=LinearRepeat, 2=PointClamp, 3=PointRepeat, 4=AnisoClamp, 5=AnisoRepeat.
    struct { VkFilter filter; VkSamplerMipmapMode mip; VkSamplerAddressMode addr; int aniso; } specs[BINDLESS_SAMPLERS] = {
        { VK_FILTER_LINEAR,  VK_SAMPLER_MIPMAP_MODE_LINEAR,  VK_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE, 0 },
        { VK_FILTER_LINEAR,  VK_SAMPLER_MIPMAP_MODE_LINEAR,  VK_SAMPLER_ADDRESS_MODE_REPEAT,        0 },
        { VK_FILTER_NEAREST, VK_SAMPLER_MIPMAP_MODE_NEAREST, VK_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE, 0 },
        { VK_FILTER_NEAREST, VK_SAMPLER_MIPMAP_MODE_NEAREST, VK_SAMPLER_ADDRESS_MODE_REPEAT,        0 },
        { VK_FILTER_LINEAR,  VK_SAMPLER_MIPMAP_MODE_LINEAR,  VK_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE, 1 },
        { VK_FILTER_LINEAR,  VK_SAMPLER_MIPMAP_MODE_LINEAR,  VK_SAMPLER_ADDRESS_MODE_REPEAT,        1 },
    };
    VkDescriptorImageInfo sampler_infos[BINDLESS_SAMPLERS];
    for (int i = 0; i < BINDLESS_SAMPLERS; i++)
    {
        VkSamplerCreateInfo si = {
            .sType = VK_STRUCTURE_TYPE_SAMPLER_CREATE_INFO,
            .magFilter = specs[i].filter,
            .minFilter = specs[i].filter,
            .mipmapMode = specs[i].mip,
            .addressModeU = specs[i].addr,
            .addressModeV = specs[i].addr,
            .addressModeW = specs[i].addr,
            .anisotropyEnable = (specs[i].aniso && anisotropy) ? VK_TRUE : VK_FALSE,
            .maxAnisotropy = (specs[i].aniso && anisotropy) ? 8.0f : 1.0f,
            .maxLod = VK_LOD_CLAMP_NONE,
        };
        if (device.create_sampler(d, &si, NULL, &device.bindless_samplers[i]) != VK_SUCCESS)
            return 0;
        sampler_infos[i] = (VkDescriptorImageInfo){ .sampler = device.bindless_samplers[i] };
    }
    VkWriteDescriptorSet write = {
        .sType = VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET,
        .dstSet = device.bindless_set,
        .dstBinding = 1,
        .dstArrayElement = 0,
        .descriptorCount = BINDLESS_SAMPLERS,
        .descriptorType = VK_DESCRIPTOR_TYPE_SAMPLER,
        .pImageInfo = sampler_infos,
    };
    device.update_descriptor_sets(d, 1, &write, 0, NULL);
    return 1;
}

static void bindless_shutdown(VkDevice d)
{
    for (int i = 0; i < IMAGES; i++)
    {
        if (images_table[i].image > GONE)
        {
            if (images_table[i].sampled_view)
                device.destroy_image_view(d, images_table[i].sampled_view, NULL);
            if (images_table[i].storage_view)
                device.destroy_image_view(d, images_table[i].storage_view, NULL);
            if (images_table[i].array_view)
                device.destroy_image_view(d, images_table[i].array_view, NULL);
        }
    }
    for (int i = 0; i < BINDLESS_SAMPLERS; i++)
        if (device.bindless_samplers[i])
            device.destroy_sampler(d, device.bindless_samplers[i], NULL);
    if (device.bindless_pool)
        device.destroy_descriptor_pool(d, device.bindless_pool, NULL);
    if (device.bindless_set_layout)
        device.destroy_set_layout(d, device.bindless_set_layout, NULL);
    if (device.empty_set_layout)
        device.destroy_set_layout(d, device.empty_set_layout, NULL);
    memset(images_table, 0, sizeof(images_table));
    memset(sampled_used, 0, sizeof(sampled_used));
    memset(storage_used, 0, sizeof(storage_used));
    memset(array_used, 0, sizeof(array_used));
    sampled_cursor = 1;
    storage_cursor = 1;
    array_cursor = 1;
}

static VKAPI_ATTR VkResult VKAPI_CALL CreatePipelineLayout(VkDevice d, const VkPipelineLayoutCreateInfo *info,
    const VkAllocationCallbacks *allocator, VkPipelineLayout *out)
{
    if (!device.bindless || !device.bindless_set_layout || !device.empty_set_layout || info->setLayoutCount > BINDLESS_SET)
    {
        VkResult plain = device.create_pipeline_layout(d, info, allocator, out);
        if (plain == VK_SUCCESS && farm_on())
            farm_saw_layout(*out, info);
        return plain;
    }
    VkDescriptorSetLayout layouts[BINDLESS_SET + 1];
    for (uint32_t i = 0; i < info->setLayoutCount; i++)
        layouts[i] = info->pSetLayouts[i];
    for (uint32_t i = info->setLayoutCount; i < BINDLESS_SET; i++)
        layouts[i] = device.empty_set_layout;
    layouts[BINDLESS_SET] = device.bindless_set_layout;
    VkPipelineLayoutCreateInfo copy = *info;
    copy.setLayoutCount = BINDLESS_SET + 1;
    copy.pSetLayouts = layouts;
    VkResult result = device.create_pipeline_layout(d, &copy, allocator, out);
    if (result == VK_SUCCESS && farm_on())
        farm_saw_layout(*out, info);
    return result;
}

static VKAPI_ATTR VkResult VKAPI_CALL CreateImage(VkDevice d, const VkImageCreateInfo *info,
    const VkAllocationCallbacks *allocator, VkImage *out)
{
    VkResult result = device.create_image(d, info, allocator, out);
    if (result == VK_SUCCESS && device.bindless && info->imageType == VK_IMAGE_TYPE_2D
        && (info->usage & (VK_IMAGE_USAGE_SAMPLED_BIT | VK_IMAGE_USAGE_STORAGE_BIT)))
    {
        pthread_mutex_lock(&lock);
        ImageEntry *e = find_image((uint64_t)*out, 1);
        if (e)
        {
            e->format = info->format;
            e->usage = info->usage;
            e->mip_levels = info->mipLevels ? info->mipLevels : 1;
            e->array_layers = info->arrayLayers ? info->arrayLayers : 1;
        }
        pthread_mutex_unlock(&lock);
    }
    return result;
}

static VKAPI_ATTR void VKAPI_CALL DestroyImage(VkDevice d, VkImage image, const VkAllocationCallbacks *allocator)
{
    VkImageView sampled_view = VK_NULL_HANDLE, storage_view = VK_NULL_HANDLE, array_view = VK_NULL_HANDLE;
    pthread_mutex_lock(&lock);
    ImageEntry *e = image ? find_image((uint64_t)image, 0) : NULL;
    if (e)
    {
        if (e->sampled_slot)
            sampled_used[e->sampled_slot] = 0;
        if (e->storage_slot)
            storage_used[e->storage_slot] = 0;
        if (e->array_slot)
            array_used[e->array_slot] = 0;
        sampled_view = e->sampled_view;
        storage_view = e->storage_view;
        array_view = e->array_view;
        memset(e, 0, sizeof(*e));
        e->image = GONE;
    }
    pthread_mutex_unlock(&lock);
    if (sampled_view)
        device.destroy_image_view(d, sampled_view, NULL);
    if (storage_view)
        device.destroy_image_view(d, storage_view, NULL);
    if (array_view)
        device.destroy_image_view(d, array_view, NULL);
    device.destroy_image(d, image, allocator);
}

// ---- sync: what SDL can't order -------------------------------------------------

static void barrier(VkCommandBuffer buffer)
{
    VkMemoryBarrier memory = {
        .sType = VK_STRUCTURE_TYPE_MEMORY_BARRIER,
        .srcAccessMask = VK_ACCESS_SHADER_WRITE_BIT | VK_ACCESS_TRANSFER_WRITE_BIT,
        .dstAccessMask = VK_ACCESS_SHADER_READ_BIT | VK_ACCESS_SHADER_WRITE_BIT | VK_ACCESS_INDIRECT_COMMAND_READ_BIT
            | VK_ACCESS_TRANSFER_READ_BIT | VK_ACCESS_TRANSFER_WRITE_BIT,
    };
    VkPipelineStageFlags shaders = VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT | VK_PIPELINE_STAGE_VERTEX_SHADER_BIT
        | VK_PIPELINE_STAGE_FRAGMENT_SHADER_BIT
        | (device.mesh ? VK_PIPELINE_STAGE_MESH_SHADER_BIT_EXT | VK_PIPELINE_STAGE_TASK_SHADER_BIT_EXT : 0);
    // Generated commands read their sequences, and write and read their preprocess buffer, in a stage of their own.
    VkPipelineStageFlags preprocess = device.generated ? VK_PIPELINE_STAGE_COMMAND_PREPROCESS_BIT_EXT : 0;
    if (device.generated)
    {
        memory.srcAccessMask |= VK_ACCESS_COMMAND_PREPROCESS_WRITE_BIT_EXT;
        memory.dstAccessMask |= VK_ACCESS_COMMAND_PREPROCESS_READ_BIT_EXT | VK_ACCESS_COMMAND_PREPROCESS_WRITE_BIT_EXT;
    }
    device.cmd_barrier(buffer, shaders | preprocess | VK_PIPELINE_STAGE_TRANSFER_BIT,
        shaders | preprocess | VK_PIPELINE_STAGE_DRAW_INDIRECT_BIT | VK_PIPELINE_STAGE_TRANSFER_BIT, 0, 1, &memory, 0, NULL, 0, NULL);
}

/// "barrier compute": compute writes before the compute and indirect reads after, when only dispatches came before.
static void barrier_compute(VkCommandBuffer buffer)
{
    VkMemoryBarrier memory = {
        .sType = VK_STRUCTURE_TYPE_MEMORY_BARRIER,
        .srcAccessMask = VK_ACCESS_SHADER_WRITE_BIT,
        .dstAccessMask = VK_ACCESS_SHADER_READ_BIT | VK_ACCESS_SHADER_WRITE_BIT | VK_ACCESS_INDIRECT_COMMAND_READ_BIT,
    };
    device.cmd_barrier(buffer, VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT,
        VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT | VK_PIPELINE_STAGE_DRAW_INDIRECT_BIT, 0, 1, &memory, 0, NULL, 0, NULL);
}

static void sync_before(VkCommandBuffer buffer)
{
    if (device.handed_out && device.sync)
        barrier(buffer);
}

static VKAPI_ATTR void VKAPI_CALL CmdDispatch(VkCommandBuffer b, uint32_t x, uint32_t y, uint32_t z)
{
    sync_before(b);
    device.cmd_dispatch(b, x, y, z);
}

static VKAPI_ATTR void VKAPI_CALL CmdDispatchIndirect(VkCommandBuffer b, VkBuffer args, VkDeviceSize offset)
{
    sync_before(b);
    device.cmd_dispatch_indirect(b, args, offset);
}

static VKAPI_ATTR void VKAPI_CALL CmdBeginRenderPass(VkCommandBuffer b, const VkRenderPassBeginInfo *info, VkSubpassContents contents)
{
    sync_before(b);
    device.cmd_begin_render_pass(b, info, contents);
}

static VKAPI_ATTR void VKAPI_CALL CmdCopyBuffer(VkCommandBuffer b, VkBuffer from, VkBuffer to, uint32_t count, const VkBufferCopy *regions)
{
    sync_before(b);
    device.cmd_copy_buffer(b, from, to, count, regions);
}

static VKAPI_ATTR void VKAPI_CALL CmdCopyBufferToImage(VkCommandBuffer b, VkBuffer from, VkImage to, VkImageLayout layout, uint32_t count, const VkBufferImageCopy *regions)
{
    sync_before(b);
    device.cmd_copy_buffer_to_image(b, from, to, layout, count, regions);
}

static void generate(VkCommandBuffer b, const char *args);
static void draw_made(VkCommandBuffer b, const char *args);
static void bindless_ready(VkCommandBuffer b, const char *args);

static VKAPI_ATTR void VKAPI_CALL CmdInsertDebugUtilsLabel(VkCommandBuffer b, const VkDebugUtilsLabelEXT *label)
{
    const char *name = label && label->pLabelName ? label->pLabelName : "";
    if (strncmp(name, "xdv:", 4) != 0)
    {
        if (device.cmd_insert_label)
            device.cmd_insert_label(b, label);
        return;
    }
    name += 4;
    if (!strcmp(name, "barrier"))
        barrier(b);
    else if (!strcmp(name, "barrier compute"))
        barrier_compute(b);
    else if (!strcmp(name, "sync on"))
        device.sync = 1;
    else if (!strcmp(name, "sync off"))
        device.sync = 0;
    else if (!strncmp(name, "generate ", 9))
        generate(b, name + 9);
    else if (!strncmp(name, "draw ", 5))
        draw_made(b, name + 5);
    else if (!strncmp(name, "bindless_ready ", 15))
        bindless_ready(b, name + 15);
}

// ---- mesh shaders: SDL's vertex stage, made a mesh stage ------------------------

#define HANDLES 4096

/// A set of handles (shader modules, pipelines) or a map of command buffer → handle, open addressed.
typedef struct { uint64_t key, value; } Slot;
static Slot mesh_modules[HANDLES], mesh_pipelines[HANDLES], bound[HANDLES];
/// Every compute/graphics pipeline → its VkPipelineLayout; command buffer → the pipeline last bound in it.
static Slot compute_pipelines[HANDLES], bound_compute[HANDLES];
static Slot graphics_pipelines[HANDLES], bound_graphics[HANDLES];

static Slot *slot_of(Slot *table, uint64_t key, int insert)
{
    uint32_t at = (uint32_t)((key * 0x9E3779B97F4A7C15ull) >> 52) & (HANDLES - 1);
    Slot *gone = NULL;
    for (int i = 0; i < HANDLES; i++, at = (at + 1) & (HANDLES - 1))
    {
        if (table[at].key == key)
            return &table[at];
        if (table[at].key == GONE && !gone)
            gone = &table[at];
        if (table[at].key == 0)
        {
            if (!insert)
                return NULL;
            Slot *slot = gone ? gone : &table[at];
            slot->key = key;
            slot->value = 0;
            return slot;
        }
    }
    if (insert && gone)
    {
        gone->key = key;
        gone->value = 0;
    }
    return insert ? gone : NULL;
}

static int has(Slot *table, uint64_t key)
{
    pthread_mutex_lock(&lock);
    int found = key && slot_of(table, key, 0) != NULL;
    pthread_mutex_unlock(&lock);
    return found;
}

static void put(Slot *table, uint64_t key, uint64_t value)
{
    pthread_mutex_lock(&lock);
    Slot *slot = slot_of(table, key, 1);
    if (slot)
        slot->value = value;
    pthread_mutex_unlock(&lock);
}

static void drop(Slot *table, uint64_t key)
{
    pthread_mutex_lock(&lock);
    Slot *slot = slot_of(table, key, 0);
    if (slot)
        slot->key = GONE;
    pthread_mutex_unlock(&lock);
}

static uint64_t value_of(Slot *table, uint64_t key)
{
    pthread_mutex_lock(&lock);
    Slot *slot = key ? slot_of(table, key, 0) : NULL;
    uint64_t value = slot ? slot->value : 0;
    pthread_mutex_unlock(&lock);
    return value;
}

#include "pipeline_farm.h"

/// What a mesh module's slot holds: MESH_ONLY, or its entry points' names (malloc'd, freed with the module) when it
/// also has a task entry point. SDL names the stage's entry "main", which a module of one entry point is; a module of
/// two keeps their own names, so the pipeline takes both from here.
#define MESH_ONLY 1
typedef struct { char mesh[128], task[128]; } Entries;

/// Copies the literal name of OpEntryPoint `at` (a nul-terminated string from word 3) into `into`.
static void entry_name(const uint32_t *code, size_t at, uint32_t count, char *into, size_t room)
{
    const char *name = (const char *)(code + at + 3);
    size_t most = (count - 3) * 4;
    size_t n = strnlen(name, most < room ? most : room - 1);
    memcpy(into, name, n);
    into[n] = 0;
}

/// Whether SPIR-V declares a mesh entry point (OpEntryPoint, execution model MeshEXT); both entry points' names go
/// into `entries`, the task's empty when there is none (TaskEXT).
static int mesh_entries(const uint32_t *code, size_t bytes, Entries *entries)
{
    size_t words = bytes / 4;
    int mesh = 0;
    entries->mesh[0] = entries->task[0] = 0;
    for (size_t at = 5; at < words;)
    {
        uint32_t count = code[at] >> 16, op = code[at] & 0xFFFF;
        if (count == 0 || at + count > words)
            break;
        if (op == 15 && count > 3 && code[at + 1] == 5365)
        {
            mesh = 1;
            entry_name(code, at, count, entries->mesh, sizeof(entries->mesh));
        }
        if (op == 15 && count > 3 && code[at + 1] == 5364)
            entry_name(code, at, count, entries->task, sizeof(entries->task));
        if (op == 54) // OpFunction: entry points are all declared before
            break;
        at += count;
    }
    return mesh;
}

static VKAPI_ATTR VkResult VKAPI_CALL CreateShaderModule(VkDevice d, const VkShaderModuleCreateInfo *info,
    const VkAllocationCallbacks *allocator, VkShaderModule *out)
{
    VkResult result = device.create_shader_module(d, info, allocator, out);
    if (result == VK_SUCCESS && farm_on())
        farm_saw_module(*out, info);
    Entries entries;
    if (result == VK_SUCCESS && device.mesh && mesh_entries(info->pCode, info->codeSize, &entries))
    {
        Entries *kept = entries.task[0] ? malloc(sizeof(Entries)) : NULL;
        if (kept)
            *kept = entries;
        put(mesh_modules, (uint64_t)*out, kept ? (uint64_t)(uintptr_t)kept : MESH_ONLY);
    }
    return result;
}

static VKAPI_ATTR void VKAPI_CALL DestroyShaderModule(VkDevice d, VkShaderModule module, const VkAllocationCallbacks *allocator)
{
    uint64_t held = value_of(mesh_modules, (uint64_t)module);
    drop(mesh_modules, (uint64_t)module);
    farm_forget(farm_modules, (uint64_t)module);
    if (held > MESH_ONLY)
        free((void *)(uintptr_t)held);
    device.destroy_shader_module(d, module, allocator);
}

static VKAPI_ATTR VkResult VKAPI_CALL CreateRenderPass(VkDevice d, const VkRenderPassCreateInfo *info,
    const VkAllocationCallbacks *allocator, VkRenderPass *out)
{
    VkResult result = device.create_render_pass(d, info, allocator, out);
    if (result == VK_SUCCESS && farm_on())
        farm_saw_pass(*out, info);
    return result;
}

static VKAPI_ATTR void VKAPI_CALL DestroyRenderPass(VkDevice d, VkRenderPass pass, const VkAllocationCallbacks *allocator)
{
    farm_forget(farm_passes, (uint64_t)pass);
    device.destroy_render_pass(d, pass, allocator);
}

static VkResult MakeGraphicsPipelines(VkDevice d, VkPipelineCache cache, uint32_t count,
    const VkGraphicsPipelineCreateInfo *infos, const VkAllocationCallbacks *allocator, VkPipeline *out)
{
    VkGraphicsPipelineCreateInfo *copies = NULL;
    VkPipelineShaderStageCreateInfo *stages = NULL;
    // Per pipeline: whether its vertex module is a mesh one, and that module's entry points when it has a task (NULL for none).
    int *meshed = calloc(count ? count : 1, sizeof(int));
    const Entries **tasks = calloc(count ? count : 1, sizeof(Entries *));
    uint32_t total = 0;
    for (uint32_t i = 0; i < count; i++)
        for (uint32_t k = 0; k < infos[i].stageCount; k++)
            if (infos[i].pStages[k].stage == VK_SHADER_STAGE_VERTEX_BIT)
            {
                uint64_t held = value_of(mesh_modules, (uint64_t)infos[i].pStages[k].module);
                meshed[i] = held != 0;
                tasks[i] = held > MESH_ONLY ? (const Entries *)(uintptr_t)held : NULL;
            }
    for (uint32_t i = 0; i < count; i++)
        total += meshed[i] ? infos[i].stageCount + (tasks[i] ? 1 : 0) : 0;
    if (total)
    {
        copies = malloc(count * sizeof(*infos));
        stages = malloc(total * sizeof(*stages));
        memcpy(copies, infos, count * sizeof(*infos));
        uint32_t at = 0;
        for (uint32_t i = 0; i < count; i++)
        {
            if (!meshed[i])
                continue;
            // The task stage, when there is one, leads: it comes from the same module, under its own entry point.
            uint32_t lead = tasks[i] ? 1 : 0, n = infos[i].stageCount + lead;
            memcpy(stages + at + lead, infos[i].pStages, infos[i].stageCount * sizeof(*stages));
            for (uint32_t k = lead; k < n; k++)
                if (stages[at + k].stage == VK_SHADER_STAGE_VERTEX_BIT)
                {
                    stages[at + k].stage = VK_SHADER_STAGE_MESH_BIT_EXT;
                    if (tasks[i])
                    {
                        stages[at + k].pName = tasks[i]->mesh;
                        stages[at] = stages[at + k];
                        stages[at].stage = VK_SHADER_STAGE_TASK_BIT_EXT;
                        stages[at].pName = tasks[i]->task;
                        stages[at].pSpecializationInfo = NULL;
                    }
                }
            copies[i].stageCount = n;
            copies[i].pStages = stages + at;
            copies[i].pVertexInputState = NULL;
            copies[i].pInputAssemblyState = NULL;
            at += n;
        }
    }
    // With statistics or generated graphics commands on, add VkPipelineCreateFlags2.
    const VkGraphicsPipelineCreateInfo *make_from = copies ? copies : infos;
    VkGraphicsPipelineCreateInfo *kept = NULL;
    VkPipelineCreateFlags2CreateInfo *flags = NULL;
    VkPipelineCreateFlags2 extra_flags = (device.generated_graphics ? VK_PIPELINE_CREATE_2_INDIRECT_BINDABLE_BIT_EXT : 0)
        | (executables ? VK_PIPELINE_CREATE_2_CAPTURE_STATISTICS_BIT_KHR : 0);
    if (extra_flags && count)
    {
        kept = malloc(count * sizeof(*kept));
        flags = malloc(count * sizeof(*flags));
        for (uint32_t i = 0; i < count; i++)
        {
            kept[i] = make_from[i];
            if (in_chain(kept[i].pNext, VK_STRUCTURE_TYPE_PIPELINE_CREATE_FLAGS_2_CREATE_INFO))
                continue;
            flags[i] = (VkPipelineCreateFlags2CreateInfo){
                .sType = VK_STRUCTURE_TYPE_PIPELINE_CREATE_FLAGS_2_CREATE_INFO,
                .pNext = kept[i].pNext,
                .flags = (VkPipelineCreateFlags2)kept[i].flags | extra_flags,
            };
            kept[i].pNext = &flags[i];
        }
        make_from = kept;
    }
    VkResult result = device.create_graphics_pipelines(d, cache, count, make_from, allocator, out);
    if (result == VK_SUCCESS && kept && executables)
        for (uint32_t i = 0; i < count; i++)
            print_statistics(d, out[i]);
    free(kept);
    free(flags);
    // A mesh pipeline the driver refuses says so, with its stages: SDL only reports "unhandled VkResult".
    if (result != VK_SUCCESS && total)
        for (uint32_t i = 0; i < count; i++)
            if (meshed[i])
                for (uint32_t k = 0; k < copies[i].stageCount; k++)
                    fprintf(stderr, "xanadu device layer: mesh pipeline refused (VkResult %d), stage %#x entry %s\n",
                        (int)result, (unsigned)copies[i].pStages[k].stage, copies[i].pStages[k].pName);
    if (result == VK_SUCCESS)
        for (uint32_t i = 0; i < count; i++)
        {
            if (meshed[i])
                put(mesh_pipelines, (uint64_t)out[i], 1);
            if (device.generated_graphics || device.bindless)
                put(graphics_pipelines, (uint64_t)out[i], (uint64_t)infos[i].layout);
        }
    free(copies);
    free(stages);
    free(meshed);
    free(tasks);
    return result;
}

static void forget_sets_with(uint64_t pipeline);

static VKAPI_ATTR void VKAPI_CALL DestroyPipeline(VkDevice d, VkPipeline pipeline, const VkAllocationCallbacks *allocator)
{
    drop(mesh_pipelines, (uint64_t)pipeline);
    if (has(compute_pipelines, (uint64_t)pipeline))
    {
        drop(compute_pipelines, (uint64_t)pipeline);
        forget_sets_with((uint64_t)pipeline);
    }
    if (has(graphics_pipelines, (uint64_t)pipeline))
    {
        drop(graphics_pipelines, (uint64_t)pipeline);
        forget_sets_with((uint64_t)pipeline);
    }
    device.destroy_pipeline(d, pipeline, allocator);
}

static VKAPI_ATTR VkResult VKAPI_CALL CreateDescriptorSetLayout(VkDevice d, const VkDescriptorSetLayoutCreateInfo *info,
    const VkAllocationCallbacks *allocator, VkDescriptorSetLayout *out)
{
    if (!device.mesh || info->bindingCount == 0)
    {
        VkResult plain = device.create_set_layout(d, info, allocator, out);
        if (plain == VK_SUCCESS && farm_on())
            farm_saw_set(*out, info);
        return plain;
    }
    VkDescriptorSetLayoutBinding *bindings = malloc(info->bindingCount * sizeof(*bindings));
    memcpy(bindings, info->pBindings, info->bindingCount * sizeof(*bindings));
    for (uint32_t i = 0; i < info->bindingCount; i++)
        if (bindings[i].stageFlags & VK_SHADER_STAGE_VERTEX_BIT)
            bindings[i].stageFlags |= VK_SHADER_STAGE_MESH_BIT_EXT | VK_SHADER_STAGE_TASK_BIT_EXT;
    VkDescriptorSetLayoutCreateInfo copy = *info;
    copy.pBindings = bindings;
    VkResult result = device.create_set_layout(d, &copy, allocator, out);
    if (result == VK_SUCCESS && farm_on())
        farm_saw_set(*out, info);
    free(bindings);
    return result;
}

static VKAPI_ATTR void VKAPI_CALL CmdBindPipeline(VkCommandBuffer b, VkPipelineBindPoint point, VkPipeline pipeline)
{
    if (device.mesh && point == VK_PIPELINE_BIND_POINT_GRAPHICS)
        put(bound, (uint64_t)b, has(mesh_pipelines, (uint64_t)pipeline));
    if (device.generated_graphics && point == VK_PIPELINE_BIND_POINT_GRAPHICS)
        put(bound_graphics, (uint64_t)b, (uint64_t)pipeline);
    if (device.generated && point == VK_PIPELINE_BIND_POINT_COMPUTE)
        put(bound_compute, (uint64_t)b, (uint64_t)pipeline);
    device.cmd_bind_pipeline(b, point, pipeline);
    if (device.bindless && device.bindless_set)
    {
        VkPipelineLayout layout = (VkPipelineLayout)value_of(
            point == VK_PIPELINE_BIND_POINT_COMPUTE ? compute_pipelines : graphics_pipelines,
            (uint64_t)pipeline);
        if (layout)
            device.cmd_bind_descriptor_sets(b, point, layout, BINDLESS_SET, 1, &device.bindless_set, 0, NULL);
    }
}

static int mesh_bound(VkCommandBuffer b)
{
    if (!device.mesh)
        return 0;
    pthread_mutex_lock(&lock);
    Slot *slot = slot_of(bound, (uint64_t)b, 0);
    int mesh = slot && slot->value;
    pthread_mutex_unlock(&lock);
    return mesh;
}

static VKAPI_ATTR void VKAPI_CALL CmdDraw(VkCommandBuffer b, uint32_t vertices, uint32_t instances, uint32_t first, uint32_t firstInstance)
{
    if (mesh_bound(b))
        device.cmd_draw_mesh(b, vertices, instances, 1);
    else
        device.cmd_draw(b, vertices, instances, first, firstInstance);
}

static VKAPI_ATTR void VKAPI_CALL CmdDrawIndirect(VkCommandBuffer b, VkBuffer args, VkDeviceSize offset, uint32_t count, uint32_t stride)
{
    if (mesh_bound(b))
        device.cmd_draw_mesh_indirect(b, args, offset, count, stride);
    else
        device.cmd_draw_indirect(b, args, offset, count, stride);
}

static VkPipelineStageFlags with_mesh(VkPipelineStageFlags stages)
{
    return device.mesh && (stages & VK_PIPELINE_STAGE_VERTEX_SHADER_BIT)
        ? stages | VK_PIPELINE_STAGE_MESH_SHADER_BIT_EXT | VK_PIPELINE_STAGE_TASK_SHADER_BIT_EXT : stages;
}

static VKAPI_ATTR void VKAPI_CALL CmdPipelineBarrier(VkCommandBuffer b, VkPipelineStageFlags from, VkPipelineStageFlags to,
    VkDependencyFlags flags, uint32_t memories, const VkMemoryBarrier *memory, uint32_t buffers, const VkBufferMemoryBarrier *buffer,
    uint32_t images, const VkImageMemoryBarrier *image)
{
    if (device.bindless && images > 0 && image)
    {
        pthread_mutex_lock(&lock);
        for (uint32_t i = 0; i < images; i++)
        {
            ImageEntry *e = find_image((uint64_t)image[i].image, 0);
            if (e)
                e->layout = image[i].newLayout;
        }
        pthread_mutex_unlock(&lock);
    }
    device.cmd_barrier(b, with_mesh(from), with_mesh(to), flags, memories, memory, buffers, buffer, images, image);
}

// ---- device-generated commands: compute passes picked and sized by the GPU -------

#define SET_MOST 256 // pipelines one execution set holds (SpinePlan.MaxPipelines)
#define SETS 64      // execution sets kept, one per list of pipelines
#define STRIDE 32    // a sequence: 8 uints (pipeline + dispatch/mesh/draw indirect args)

/// An execution set over a list of pipelines (kind: 0 compute, 1 vertex draw, 2 mesh draw), its commands layout, and preprocess buffer.
typedef struct
{
    uint64_t pipelines[SET_MOST];
    uint32_t count, most;
    int kind;
    VkIndirectExecutionSetEXT set;
    VkIndirectCommandsLayoutEXT layout;
    VkBuffer preprocess;
    VkDeviceMemory memory;
    VkDeviceAddress address;
    VkDeviceSize size;
} Generated;

static Generated generated[SETS];

static VkResult MakeComputePipelines(VkDevice d, VkPipelineCache cache, uint32_t count,
    const VkComputePipelineCreateInfo *infos, const VkAllocationCallbacks *allocator, VkPipeline *out)
{
    // Every compute pipeline can go in an execution set: generated commands bind only those made indirect-bindable.
    VkPipelineCreateFlags2 ours = (device.generated ? VK_PIPELINE_CREATE_2_INDIRECT_BINDABLE_BIT_EXT : 0)
        | (executables ? VK_PIPELINE_CREATE_2_CAPTURE_STATISTICS_BIT_KHR : 0);
    if (count == 0)
        return device.create_compute_pipelines(d, cache, count, infos, allocator, out);
    if (!ours)
    {
        VkResult result = device.create_compute_pipelines(d, cache, count, infos, allocator, out);
        if (result == VK_SUCCESS && device.bindless)
            for (uint32_t i = 0; i < count; i++)
                put(compute_pipelines, (uint64_t)out[i], (uint64_t)infos[i].layout);
        return result;
    }
    VkComputePipelineCreateInfo *copies = malloc(count * sizeof(*copies));
    VkPipelineCreateFlags2CreateInfo *flags = malloc(count * sizeof(*flags));
    for (uint32_t i = 0; i < count; i++)
    {
        copies[i] = infos[i];
        if (in_chain(infos[i].pNext, VK_STRUCTURE_TYPE_PIPELINE_CREATE_FLAGS_2_CREATE_INFO))
            continue;
        flags[i] = (VkPipelineCreateFlags2CreateInfo){
            .sType = VK_STRUCTURE_TYPE_PIPELINE_CREATE_FLAGS_2_CREATE_INFO,
            .pNext = infos[i].pNext,
            .flags = (VkPipelineCreateFlags2)infos[i].flags | ours,
        };
        copies[i].pNext = &flags[i];
    }
    VkResult result = device.create_compute_pipelines(d, cache, count, copies, allocator, out);
    if (result == VK_SUCCESS)
        for (uint32_t i = 0; i < count; i++)
        {
            if (device.generated || device.bindless)
                put(compute_pipelines, (uint64_t)out[i], (uint64_t)infos[i].layout);
            print_statistics(d, out[i]);
        }
    free(copies);
    free(flags);
    return result;
}

static void release(Generated *g)
{
    if (g->set)
        device.destroy_execution_set(device.device, g->set, NULL);
    if (g->layout)
        device.destroy_commands_layout(device.device, g->layout, NULL);
    if (g->preprocess)
        device.destroy_buffer(device.device, g->preprocess, NULL);
    if (g->memory)
        device.free_memory(device.device, g->memory, NULL);
    memset(g, 0, sizeof(*g));
}

/// SDL destroys a pipeline once no command buffer in flight uses it, so a set holding it can go then too.
static void forget_sets_with(uint64_t pipeline)
{
    pthread_mutex_lock(&lock);
    for (int i = 0; i < SETS; i++)
        for (uint32_t k = 0; k < generated[i].count; k++)
            if (generated[i].pipelines[k] == pipeline)
            {
                release(&generated[i]);
                break;
            }
    pthread_mutex_unlock(&lock);
}

static int memory_type(uint32_t allowed, VkMemoryPropertyFlags wanted)
{
    VkPhysicalDeviceMemoryProperties memory;
    instance.memory_properties(device.physical, &memory);
    for (uint32_t i = 0; i < memory.memoryTypeCount; i++)
        if ((allowed & (1u << i)) && (memory.memoryTypes[i].propertyFlags & wanted) == wanted)
            return (int)i;
    for (uint32_t i = 0; i < memory.memoryTypeCount; i++)
        if (allowed & (1u << i))
            return (int)i;
    return -1;
}

/// The commands layout of a kind of set (Generated.kind): a pipeline index at 0, a dispatch or draw at 4.
static VkResult make_commands_layout(int kind, VkPipelineLayout pipelineLayout, VkIndirectCommandsLayoutEXT *out)
{
    VkShaderStageFlags stages = kind == 0 ? VK_SHADER_STAGE_COMPUTE_BIT
        : kind == 2 ? (VK_SHADER_STAGE_MESH_BIT_EXT | VK_SHADER_STAGE_FRAGMENT_BIT)
        : (VK_SHADER_STAGE_VERTEX_BIT | VK_SHADER_STAGE_FRAGMENT_BIT);
    VkIndirectCommandsTokenTypeEXT drawToken = kind == 0 ? VK_INDIRECT_COMMANDS_TOKEN_TYPE_DISPATCH_EXT
        : kind == 2 ? VK_INDIRECT_COMMANDS_TOKEN_TYPE_DRAW_MESH_TASKS_EXT
        : VK_INDIRECT_COMMANDS_TOKEN_TYPE_DRAW_EXT;
    VkIndirectCommandsExecutionSetTokenEXT pick = {
        .type = VK_INDIRECT_EXECUTION_SET_INFO_TYPE_PIPELINES_EXT, .shaderStages = stages,
    };
    VkIndirectCommandsLayoutTokenEXT tokens[2] = {
        { .sType = VK_STRUCTURE_TYPE_INDIRECT_COMMANDS_LAYOUT_TOKEN_EXT, .type = VK_INDIRECT_COMMANDS_TOKEN_TYPE_EXECUTION_SET_EXT,
            .data.pExecutionSet = &pick, .offset = 0 },
        { .sType = VK_STRUCTURE_TYPE_INDIRECT_COMMANDS_LAYOUT_TOKEN_EXT, .type = drawToken, .offset = 4 },
    };
    VkIndirectCommandsLayoutCreateInfoEXT layout = {
        .sType = VK_STRUCTURE_TYPE_INDIRECT_COMMANDS_LAYOUT_CREATE_INFO_EXT,
        .shaderStages = stages,
        .indirectStride = STRIDE,
        .pipelineLayout = pipelineLayout,
        .tokenCount = 2,
        .pTokens = tokens,
    };
    return device.create_commands_layout(device.device, &layout, NULL, out);
}

/// NVIDIA's driver takes 150 ms over the first commands layout for draws, in every process, and nothing over the ones
/// after it. So a first one, never used, is made beside the app's start-up as soon as there is a device.
static struct
{
    pthread_t thread;
    int started;
    VkPipelineLayout pipelines;
    VkIndirectCommandsLayoutEXT commands;
} first_layout;

static void *make_first_layout(void *unused)
{
    VkPipelineLayoutCreateInfo empty = { .sType = VK_STRUCTURE_TYPE_PIPELINE_LAYOUT_CREATE_INFO };
    if (device.create_pipeline_layout(device.device, &empty, NULL, &first_layout.pipelines) == VK_SUCCESS
        && make_commands_layout(1, first_layout.pipelines, &first_layout.commands) != VK_SUCCESS)
        first_layout.commands = VK_NULL_HANDLE;
    return unused;
}

/// Before the device goes.
static void drop_first_layout(void)
{
    if (!first_layout.started)
        return;
    pthread_join(first_layout.thread, NULL);
    if (first_layout.commands)
        device.destroy_commands_layout(device.device, first_layout.commands, NULL);
    if (first_layout.pipelines)
        device.destroy_pipeline_layout(device.device, first_layout.pipelines, NULL);
    memset(&first_layout, 0, sizeof(first_layout));
}

/// Makes `g`'s execution set (pipelines[0] its initial one), its commands layout, and a
/// preprocess buffer for `most` sequences. Called with the lock held; 0 when the driver refuses any of it.
static int make(Generated *g, VkPipelineLayout pipelineLayout)
{
    VkIndirectExecutionSetPipelineInfoEXT pipelines = {
        .sType = VK_STRUCTURE_TYPE_INDIRECT_EXECUTION_SET_PIPELINE_INFO_EXT,
        .initialPipeline = (VkPipeline)g->pipelines[0],
        .maxPipelineCount = g->count,
    };
    VkIndirectExecutionSetCreateInfoEXT set = {
        .sType = VK_STRUCTURE_TYPE_INDIRECT_EXECUTION_SET_CREATE_INFO_EXT,
        .type = VK_INDIRECT_EXECUTION_SET_INFO_TYPE_PIPELINES_EXT,
        .info.pPipelineInfo = &pipelines,
    };
    if (device.create_execution_set(device.device, &set, NULL, &g->set) != VK_SUCCESS)
        return 0;
    VkWriteIndirectExecutionSetPipelineEXT writes[SET_MOST];
    for (uint32_t k = 1; k < g->count; k++)
        writes[k - 1] = (VkWriteIndirectExecutionSetPipelineEXT){
            .sType = VK_STRUCTURE_TYPE_WRITE_INDIRECT_EXECUTION_SET_PIPELINE_EXT, .index = k, .pipeline = (VkPipeline)g->pipelines[k],
        };
    if (g->count > 1)
        device.update_execution_set(device.device, g->set, g->count - 1, writes);

    if (make_commands_layout(g->kind, pipelineLayout, &g->layout) != VK_SUCCESS)
        return 0;

    VkGeneratedCommandsMemoryRequirementsInfoEXT asked = {
        .sType = VK_STRUCTURE_TYPE_GENERATED_COMMANDS_MEMORY_REQUIREMENTS_INFO_EXT,
        .indirectExecutionSet = g->set,
        .indirectCommandsLayout = g->layout,
        .maxSequenceCount = g->most,
    };
    VkMemoryRequirements2 needs = { .sType = VK_STRUCTURE_TYPE_MEMORY_REQUIREMENTS_2 };
    device.generated_requirements(device.device, &asked, &needs);
    g->size = needs.memoryRequirements.size;
    if (g->size == 0)
        return 1;
    VkBufferUsageFlags2CreateInfo usage = {
        .sType = VK_STRUCTURE_TYPE_BUFFER_USAGE_FLAGS_2_CREATE_INFO,
        .usage = VK_BUFFER_USAGE_2_PREPROCESS_BUFFER_BIT_EXT | VK_BUFFER_USAGE_2_SHADER_DEVICE_ADDRESS_BIT,
    };
    VkBufferCreateInfo buffer = {
        .sType = VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO, .pNext = &usage, .size = g->size, .sharingMode = VK_SHARING_MODE_EXCLUSIVE,
    };
    if (device.create_buffer(device.device, &buffer, NULL, &g->preprocess) != VK_SUCCESS)
        return 0;
    VkMemoryRequirements own;
    device.buffer_requirements(device.device, g->preprocess, &own);
    int type = memory_type(needs.memoryRequirements.memoryTypeBits & own.memoryTypeBits, VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT);
    VkMemoryAllocateFlagsInfo flags = { .sType = VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_FLAGS_INFO, .flags = VK_MEMORY_ALLOCATE_DEVICE_ADDRESS_BIT };
    VkDeviceSize alignment = own.alignment > needs.memoryRequirements.alignment ? own.alignment : needs.memoryRequirements.alignment;
    VkMemoryAllocateInfo allocate = {
        .sType = VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO, .pNext = &flags,
        .allocationSize = (own.size > g->size ? own.size : g->size) + alignment, .memoryTypeIndex = (uint32_t)type,
    };
    if (type < 0 || device.allocate_memory(device.device, &allocate, NULL, &g->memory) != VK_SUCCESS
        || device.bind_buffer_memory(device.device, g->preprocess, g->memory, 0) != VK_SUCCESS)
        return 0;
    VkBufferDeviceAddressInfo at = { .sType = VK_STRUCTURE_TYPE_BUFFER_DEVICE_ADDRESS_INFO, .buffer = g->preprocess };
    g->address = device.buffer_address(device.device, &at);
    return 1;
}

/// The kept set for exactly these pipelines and kind with room for `most` sequences, made when there is none. A
/// smaller one stays for the frames still drawing with it, until its pipelines go.
static Generated *set_for(const uint64_t *pipelines, uint32_t count, uint32_t most, VkPipelineLayout layout, int kind)
{
    Generated *found = NULL, *empty = NULL;
    for (int i = 0; i < SETS && !found; i++)
    {
        Generated *g = &generated[i];
        if (!g->count)
            empty = empty ? empty : g;
        else if (g->count == count && g->kind == kind && g->most >= most && !memcmp(g->pipelines, pipelines, count * sizeof(uint64_t)))
            found = g;
    }
    if (found)
        return found;
    Generated *g = empty ? empty : &generated[0];
    release(g);
    memcpy(g->pipelines, pipelines, count * sizeof(uint64_t));
    g->count = count;
    g->most = most;
    g->kind = kind;
    if (make(g, layout))
        return g;
    release(g);
    return NULL;
}

static void refuse(const char *why, const char *args)
{
    static int said;
    if (said++ < 8)
        fprintf(stderr, "xanadu device layer: xdv:generate %s refused: %s\n", args, why);
}

/// "most commands count p0 p1 …": runs the GPU's sequences over the pipelines named, then binds again what SDL bound last.
static void generate(VkCommandBuffer b, const char *args)
{
    char *end;
    uint32_t most = (uint32_t)strtoul(args, &end, 0);
    uint64_t commands = strtoull(end, &end, 0);
    uint64_t count = strtoull(end, &end, 0);
    uint64_t pipelines[SET_MOST];
    uint32_t n = 0;
    int over = 0;
    for (const char *at = end;; at = end)
    {
        uint64_t pipeline = strtoull(at, &end, 0);
        if (end == at)
            break;
        if (n == SET_MOST)
        {
            over = 1;
            break;
        }
        pipelines[n++] = pipeline;
    }
    if (over)
        return refuse("more pipelines than an execution set holds (SET_MOST)", args);
    if (!device.generated)
        return refuse("generated commands are off", args);
    if (n == 0 || most == 0 || commands == 0)
        return refuse("needs a sequence count, a commands address and a pipeline", args);
    VkPipelineLayout layout = (VkPipelineLayout)value_of(compute_pipelines, pipelines[0]);
    for (uint32_t k = 0; k < n; k++)
        if (!has(compute_pipelines, pipelines[k]) || value_of(compute_pipelines, pipelines[k]) != (uint64_t)layout)
            return refuse("every pipeline must be a compute pipeline on the same layout as the first", args);

    pthread_mutex_lock(&lock);
    Generated *g = set_for(pipelines, n, most, layout, 0);
    VkGeneratedCommandsInfoEXT info = {0};
    if (g)
        info = (VkGeneratedCommandsInfoEXT){
            .sType = VK_STRUCTURE_TYPE_GENERATED_COMMANDS_INFO_EXT,
            .shaderStages = VK_SHADER_STAGE_COMPUTE_BIT,
            .indirectExecutionSet = g->set,
            .indirectCommandsLayout = g->layout,
            .indirectAddress = commands,
            .indirectAddressSize = (VkDeviceSize)most * STRIDE,
            .preprocessAddress = g->address,
            .preprocessSize = g->size,
            .maxSequenceCount = most,
            .sequenceCountAddress = count,
        };
    pthread_mutex_unlock(&lock);
    if (!g)
        return refuse("the driver refused its execution set, layout or preprocess buffer", args);
    // What wrote the sequences, and an earlier run's preprocess buffer, come first.
    barrier(b);
    device.cmd_execute_generated(b, VK_FALSE, &info);
    // The bound pipeline is undefined after; SDL thinks its own is still bound.
    uint64_t was = value_of(bound_compute, (uint64_t)b);
    if (was)
        device.cmd_bind_pipeline(b, VK_PIPELINE_BIND_POINT_COMPUTE, (VkPipeline)was);
}

/// A generated graphics/mesh draw, parsed and checked once (xdv_draw_make) and run by its id ("xdv:draw <id>") inside an
/// active render pass: a frame names it, not its pipelines.
typedef struct
{
    int mesh;
    uint32_t most, n;
    uint64_t commands, count;
    VkPipelineLayout layout;
    uint64_t pipelines[SET_MOST];
} Draw;

#define DRAWS 256 // draws made and kept; the same one made again gets its id back
static Draw draws[DRAWS];
static uint32_t draws_made;

/// "mesh most commands count p0 p1 …" into `d`, every pipeline checked: 0 (and why, once) when it can't run.
static int parse_draw(Draw *d, const char *args)
{
    char *end;
    memset(d, 0, sizeof(*d));
    d->mesh = (int)strtol(args, &end, 0);
    d->most = (uint32_t)strtoul(end, &end, 0);
    d->commands = strtoull(end, &end, 0);
    d->count = strtoull(end, &end, 0);
    for (const char *at = end;; at = end)
    {
        uint64_t pipeline = strtoull(at, &end, 0);
        if (end == at)
            break;
        if (d->n == SET_MOST)
            return refuse("more pipelines than an execution set holds (SET_MOST)", args), 0;
        d->pipelines[d->n++] = pipeline;
    }
    if (!device.generated_graphics)
        return refuse("generated graphics commands are off", args), 0;
    if (d->n == 0 || d->most == 0 || d->commands == 0)
        return refuse("needs a sequence count, a commands address and a pipeline", args), 0;
    d->layout = (VkPipelineLayout)value_of(graphics_pipelines, d->pipelines[0]);
    for (uint32_t k = 0; k < d->n; k++)
        if (!has(graphics_pipelines, d->pipelines[k]) || value_of(graphics_pipelines, d->pipelines[k]) != (uint64_t)d->layout)
            return refuse("every pipeline must be a graphics pipeline on the same layout as the first", args), 0;
    return 1;
}

/// The draw's id for the app to name in "xdv:draw <id>", or -1 when it can't run.
EXPORT int xdv_draw_make(const char *args)
{
    Draw d;
    if (!parse_draw(&d, args))
        return -1;
    pthread_mutex_lock(&lock);
    int id = -1;
    for (uint32_t i = 0; i < DRAWS && i < draws_made && id < 0; i++)
        if (!memcmp(&draws[i], &d, sizeof(d)))
            id = (int)i;
    if (id < 0)
    {
        id = (int)(draws_made++ % DRAWS);
        draws[id] = d;
    }
    pthread_mutex_unlock(&lock);
    return id;
}

/// "<id>": runs the draw made under it over the GPU's sequences, then binds again what SDL bound last.
static void draw_made(VkCommandBuffer b, const char *args)
{
    long id = strtol(args, NULL, 10);
    if (id < 0 || id >= DRAWS)
        return refuse("names no draw made", args);
    pthread_mutex_lock(&lock);
    const Draw *d = &draws[id];
    Generated *g = d->n ? set_for(d->pipelines, d->n, d->most, d->layout, d->mesh ? 2 : 1) : NULL;
    VkGeneratedCommandsInfoEXT info = {0};
    if (g)
        info = (VkGeneratedCommandsInfoEXT){
            .sType = VK_STRUCTURE_TYPE_GENERATED_COMMANDS_INFO_EXT,
            .shaderStages = d->mesh ? (VK_SHADER_STAGE_MESH_BIT_EXT | VK_SHADER_STAGE_FRAGMENT_BIT)
                                    : (VK_SHADER_STAGE_VERTEX_BIT | VK_SHADER_STAGE_FRAGMENT_BIT),
            .indirectExecutionSet = g->set,
            .indirectCommandsLayout = g->layout,
            .indirectAddress = d->commands,
            .indirectAddressSize = (VkDeviceSize)d->most * STRIDE,
            .preprocessAddress = g->address,
            .preprocessSize = g->size,
            .maxSequenceCount = d->most,
            .sequenceCountAddress = d->count,
        };
    pthread_mutex_unlock(&lock);
    if (!g)
        return refuse("the driver refused its graphics execution set, layout or preprocess buffer", args);
    device.cmd_execute_generated(b, VK_FALSE, &info);
    uint64_t was = value_of(bound_graphics, (uint64_t)b);
    if (was)
        device.cmd_bind_pipeline(b, VK_PIPELINE_BIND_POINT_GRAPHICS, (VkPipeline)was);
}

// ---- device creation: features and extensions ----------------------------------

/// An extension switched on when the device has it, with every feature its struct reports.
typedef struct
{
    const char *name;
    VkStructureType type;
    size_t size;
    uint32_t api; // the device version it needs
} Extra;

static const Extra extras[] = {
    // Signed % with a negative operand: without it Vulkan leaves the result undefined (NVIDIA gives -4 % 24 == 12).
    { VK_KHR_MAINTENANCE_8_EXTENSION_NAME, VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_MAINTENANCE_8_FEATURES_KHR,
        sizeof(VkPhysicalDeviceMaintenance8FeaturesKHR), VK_API_VERSION_1_1 },
    { VK_EXT_SHADER_ATOMIC_FLOAT_EXTENSION_NAME, VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_SHADER_ATOMIC_FLOAT_FEATURES_EXT,
        sizeof(VkPhysicalDeviceShaderAtomicFloatFeaturesEXT), VK_API_VERSION_1_0 },
    { VK_EXT_SHADER_ATOMIC_FLOAT_2_EXTENSION_NAME, VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_SHADER_ATOMIC_FLOAT_2_FEATURES_EXT,
        sizeof(VkPhysicalDeviceShaderAtomicFloat2FeaturesEXT), VK_API_VERSION_1_0 },
    { VK_KHR_SHADER_CLOCK_EXTENSION_NAME, VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_SHADER_CLOCK_FEATURES_KHR,
        sizeof(VkPhysicalDeviceShaderClockFeaturesKHR), VK_API_VERSION_1_0 },
    { VK_EXT_SHADER_IMAGE_ATOMIC_INT64_EXTENSION_NAME, VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_SHADER_IMAGE_ATOMIC_INT64_FEATURES_EXT,
        sizeof(VkPhysicalDeviceShaderImageAtomicInt64FeaturesEXT), VK_API_VERSION_1_0 },
    { VK_KHR_COMPUTE_SHADER_DERIVATIVES_EXTENSION_NAME, VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_COMPUTE_SHADER_DERIVATIVES_FEATURES_KHR,
        sizeof(VkPhysicalDeviceComputeShaderDerivativesFeaturesKHR), VK_API_VERSION_1_0 },
    { VK_EXT_MESH_SHADER_EXTENSION_NAME, VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_MESH_SHADER_FEATURES_EXT,
        sizeof(VkPhysicalDeviceMeshShaderFeaturesEXT), VK_API_VERSION_1_2 },
    { VK_EXT_DEVICE_GENERATED_COMMANDS_EXTENSION_NAME, VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_DEVICE_GENERATED_COMMANDS_FEATURES_EXT,
        sizeof(VkPhysicalDeviceDeviceGeneratedCommandsFeaturesEXT), VK_API_VERSION_1_4 },
    { VK_KHR_PIPELINE_EXECUTABLE_PROPERTIES_EXTENSION_NAME, VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_PIPELINE_EXECUTABLE_PROPERTIES_FEATURES_KHR,
        sizeof(VkPhysicalDevicePipelineExecutablePropertiesFeaturesKHR), VK_API_VERSION_1_0 },
};
#define EXTRAS (int)(sizeof(extras) / sizeof(extras[0]))

/// Everything the device is asked for: the core structs, then one per extra it has.
typedef struct
{
    VkPhysicalDeviceFeatures2 core;
    VkPhysicalDeviceVulkan11Features v11;
    VkPhysicalDeviceVulkan12Features v12;
    VkPhysicalDeviceVulkan13Features v13;
    VkPhysicalDeviceVulkan14Features v14;
    VkBaseOutStructure *extra[EXTRAS];
    const char *names[256];
} Ask;

static void chain_on(void ***tail, void *s)
{
    **tail = s;
    *tail = (void **)&((VkBaseOutStructure *)s)->pNext;
}

/// Fills `ask` with what the device has and chains it; the same structs are then what's switched on.
static void query(Ask *ask, VkPhysicalDevice physical, uint32_t api, const int *have)
{
    memset(ask, 0, sizeof(*ask) - sizeof(ask->names));
    ask->core.sType = VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_FEATURES_2;
    ask->v11.sType = VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_1_FEATURES;
    ask->v12.sType = VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_2_FEATURES;
    ask->v13.sType = VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_3_FEATURES;
    ask->v14.sType = VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_4_FEATURES;
    void **tail = &ask->core.pNext;
    if (api >= VK_API_VERSION_1_2)
    {
        chain_on(&tail, &ask->v11);
        chain_on(&tail, &ask->v12);
    }
    if (api >= VK_API_VERSION_1_3)
        chain_on(&tail, &ask->v13);
    if (api >= VK_API_VERSION_1_4)
        chain_on(&tail, &ask->v14);
    for (int i = 0; i < EXTRAS; i++)
    {
        if (!have[i])
            continue;
        ask->extra[i] = calloc(1, extras[i].size);
        ask->extra[i]->sType = extras[i].type;
        chain_on(&tail, ask->extra[i]);
    }
    instance.physical_features(physical, &ask->core);
}

/// What stays off though the device has it: robustness costs on every access, sparse memory changes allocation.
static void trim(Ask *ask)
{
    VkPhysicalDeviceFeatures *f = &ask->core.features;
    f->robustBufferAccess = VK_FALSE;
    f->sparseBinding = f->sparseResidencyBuffer = f->sparseResidencyImage2D = f->sparseResidencyImage3D = VK_FALSE;
    f->sparseResidency2Samples = f->sparseResidency4Samples = f->sparseResidency8Samples = VK_FALSE;
    f->sparseResidency16Samples = f->sparseResidencyAliased = VK_FALSE;
    ask->v12.bufferDeviceAddressCaptureReplay = ask->v12.bufferDeviceAddressMultiDevice = VK_FALSE;
    ask->v13.robustImageAccess = VK_FALSE;
    ask->v14.pipelineRobustness = VK_FALSE;
    for (int i = 0; i < EXTRAS; i++)
        if (ask->extra[i] && ask->extra[i]->sType == VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_MESH_SHADER_FEATURES_EXT)
            ((VkPhysicalDeviceMeshShaderFeaturesEXT *)ask->extra[i])->primitiveFragmentShadingRateMeshShader = VK_FALSE;
}

/// Leaves out of the chain every struct the app already gave (it keeps its own), and ORs the app's core features in.
static void merge(Ask *ask, const VkDeviceCreateInfo *info)
{
    if (info->pEnabledFeatures)
    {
        const VkBool32 *theirs = (const VkBool32 *)info->pEnabledFeatures;
        VkBool32 *ours = (VkBool32 *)&ask->core.features;
        for (size_t i = 0; i < sizeof(VkPhysicalDeviceFeatures) / sizeof(VkBool32); i++)
            ours[i] |= theirs[i];
    }
    void **tail = &ask->core.pNext;
    for (VkBaseOutStructure *s = *tail; s;)
    {
        VkBaseOutStructure *next = s->pNext;
        if (!in_chain(info->pNext, s->sType))
            chain_on(&tail, s);
        s = next;
    }
    *tail = (void *)info->pNext;
}

/// Whether the device's generated commands can bind pipelines for `stages` from an execution set.
static int generated_stages(VkPhysicalDevice physical, VkShaderStageFlags stages)
{
    if (!instance.physical_properties2)
        return 0;
    VkPhysicalDeviceDeviceGeneratedCommandsPropertiesEXT generated = {
        .sType = VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_DEVICE_GENERATED_COMMANDS_PROPERTIES_EXT,
    };
    VkPhysicalDeviceProperties2 properties = { .sType = VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_PROPERTIES_2, .pNext = &generated };
    instance.physical_properties2(physical, &properties);
    return (generated.supportedIndirectCommandsShaderStagesPipelineBinding & stages) == stages
        && generated.maxIndirectPipelineCount >= SET_MOST;
}


// ---- Pipeline cache on disk: the app names a file for the next pipeline this thread makes (xdv_cache_file); the
// layer builds it through a VkPipelineCache loaded from that file and writes the cache back. The app owns the folders
// (one per stack version) and deletes an old version's when a new one is made, so nothing stale piles up.
static __thread char cache_file[1024];

EXPORT void xdv_cache_file(const char *path)
{
    snprintf(cache_file, sizeof cache_file, "%s", path ? path : "");
}

static VkPipelineCache open_cache(VkDevice d, const char *path)
{
    void *data = NULL;
    size_t size = 0;
    FILE *file = fopen(path, "rb");
    if (file)
    {
        if (fseek(file, 0, SEEK_END) == 0)
        {
            long length = ftell(file);
            if (length > 0 && fseek(file, 0, SEEK_SET) == 0 && (data = malloc((size_t)length)))
                size = fread(data, 1, (size_t)length, file);
        }
        fclose(file);
    }
    VkPipelineCacheCreateInfo info = { .sType = VK_STRUCTURE_TYPE_PIPELINE_CACHE_CREATE_INFO, .initialDataSize = size, .pInitialData = data };
    VkPipelineCache cache = VK_NULL_HANDLE;
    if (device.create_pipeline_cache(d, &info, NULL, &cache) != VK_SUCCESS)
    {
        // Data from another driver or version: start empty.
        info.initialDataSize = 0;
        info.pInitialData = NULL;
        if (device.create_pipeline_cache(d, &info, NULL, &cache) != VK_SUCCESS)
            cache = VK_NULL_HANDLE;
    }
    free(data);
    return cache;
}

static void save_cache(VkDevice d, VkPipelineCache cache, const char *path)
{
    size_t size = 0;
    if (device.get_pipeline_cache_data(d, cache, &size, NULL) != VK_SUCCESS || size == 0)
        return;
    void *data = malloc(size);
    if (data && device.get_pipeline_cache_data(d, cache, &size, data) == VK_SUCCESS)
    {
        // A name of its own: two threads, or two processes, may make the same pipeline at once.
        char partial[1040];
        snprintf(partial, sizeof partial, "%s.XXXXXX", path);
        int made = mkstemp(partial);
        FILE *file = made >= 0 ? fdopen(made, "wb") : NULL;
        if (file)
        {
            int ok = fwrite(data, 1, size, file) == size;
            fclose(file);
            if (ok)
                rename(partial, path);
            else
                remove(partial);
        }
    }
    free(data);
}

/// The file named for this thread's next pipeline, taken (so it names one pipeline only); NULL when none was.
static int take_cache_file(char *out, size_t size)
{
    if (!cache_file[0] || !device.create_pipeline_cache)
        return 0;
    snprintf(out, size, "%s", cache_file);
    cache_file[0] = 0;
    return 1;
}

static VKAPI_ATTR VkResult VKAPI_CALL CreateGraphicsPipelines(VkDevice d, VkPipelineCache cache, uint32_t count,
    const VkGraphicsPipelineCreateInfo *infos, const VkAllocationCallbacks *allocator, VkPipeline *out)
{
    char path[1024];
    if (cache != VK_NULL_HANDLE || count != 1 || !take_cache_file(path, sizeof path))
        return MakeGraphicsPipelines(d, cache, count, infos, allocator, out);
    int here = farm_ahead(path, NULL, infos);
    VkPipelineCache ours = open_cache(d, path);
    VkResult result = MakeGraphicsPipelines(d, ours, count, infos, allocator, out);
    if (here)
        farm_built();
    if (ours)
    {
        if (result == VK_SUCCESS)
            save_cache(d, ours, path);
        device.destroy_pipeline_cache(d, ours, NULL);
    }
    return result;
}

static VKAPI_ATTR VkResult VKAPI_CALL CreateComputePipelines(VkDevice d, VkPipelineCache cache, uint32_t count,
    const VkComputePipelineCreateInfo *infos, const VkAllocationCallbacks *allocator, VkPipeline *out)
{
    char path[1024];
    if (cache != VK_NULL_HANDLE || count != 1 || !take_cache_file(path, sizeof path))
        return MakeComputePipelines(d, cache, count, infos, allocator, out);
    int here = farm_ahead(path, infos, NULL);
    VkPipelineCache ours = open_cache(d, path);
    VkResult result = MakeComputePipelines(d, ours, count, infos, allocator, out);
    if (here)
        farm_built();
    if (ours)
    {
        if (result == VK_SUCCESS)
            save_cache(d, ours, path);
        device.destroy_pipeline_cache(d, ours, NULL);
    }
    return result;
}

static VKAPI_ATTR VkResult VKAPI_CALL CreateDevice(VkPhysicalDevice physical, const VkDeviceCreateInfo *info,
    const VkAllocationCallbacks *allocator, VkDevice *out)
{
    VkLayerDeviceCreateInfo *chain = (VkLayerDeviceCreateInfo *)info->pNext;
    while (chain && !(chain->sType == VK_STRUCTURE_TYPE_LOADER_DEVICE_CREATE_INFO && chain->function == VK_LAYER_LINK_INFO))
        chain = (VkLayerDeviceCreateInfo *)chain->pNext;
    if (!chain)
        return VK_ERROR_INITIALIZATION_FAILED;
    PFN_vkGetInstanceProcAddr next_gipa = chain->u.pLayerInfo->pfnNextGetInstanceProcAddr;
    PFN_vkGetDeviceProcAddr next_gdpa = chain->u.pLayerInfo->pfnNextGetDeviceProcAddr;
    chain->u.pLayerInfo = chain->u.pLayerInfo->pNext;
    PFN_vkCreateDevice create = (PFN_vkCreateDevice)next_gipa(instance.instance, "vkCreateDevice");

    VkPhysicalDeviceProperties properties = {0};
    instance.physical_properties(physical, &properties);
    memcpy(driver, &properties.vendorID, 4);
    memcpy(driver + 4, &properties.deviceID, 4);
    memcpy(driver + 8, properties.pipelineCacheUUID, VK_UUID_SIZE);
    uint32_t api = properties.apiVersion < instance.api ? properties.apiVersion : instance.api;

    uint32_t count = 0;
    instance.device_extensions(physical, NULL, &count, NULL);
    VkExtensionProperties *listed = calloc(count ? count : 1, sizeof(VkExtensionProperties));
    instance.device_extensions(physical, NULL, &count, listed);
    int have[EXTRAS] = {0};
    for (int i = 0; i < EXTRAS; i++)
        for (uint32_t j = 0; j < count && extras[i].api <= api; j++)
            have[i] |= !strcmp(listed[j].extensionName, extras[i].name);
    free(listed);

    Ask *ask = calloc(1, sizeof(Ask));
    VkDeviceCreateInfo copy = *info;
    int names = 0;
    for (uint32_t i = 0; i < info->enabledExtensionCount && names < 200; i++)
        ask->names[names++] = info->ppEnabledExtensionNames[i];
    VkResult result;
    if (api >= VK_API_VERSION_1_2 && instance.physical_features && !in_chain(info->pNext, VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_FEATURES_2))
    {
        query(ask, physical, api, have);
        trim(ask);
        merge(ask, info);
        for (int i = 0; i < EXTRAS; i++)
        {
            int listed_already = 0;
            for (int j = 0; j < names; j++)
                listed_already |= !strcmp(ask->names[j], extras[i].name);
            if (have[i] && !listed_already)
                ask->names[names++] = extras[i].name;
        }
        copy.pNext = &ask->core;
        copy.pEnabledFeatures = NULL;
        copy.enabledExtensionCount = (uint32_t)names;
        copy.ppEnabledExtensionNames = ask->names;
        result = create(physical, &copy, allocator, out);
    }
    else
    {
        // An app that brings its own Features2, or a device older than 1.2: leave it as asked.
        result = create(physical, info, allocator, out);
        memset(ask, 0, sizeof(*ask));
    }

    if (result == VK_SUCCESS)
    {
        pthread_mutex_lock(&lock);
        VkDevice d = *out;
        memset(&device, 0, sizeof(device));
        device.key = key_of(d);
        device.device = d;
        device.sync = 1;
        device.addresses = ask->v12.bufferDeviceAddress == VK_TRUE;
        device.next_gdpa = next_gdpa;
#define LOAD(field, name) device.field = (void *)next_gdpa(d, name)
        LOAD(destroy_device, "vkDestroyDevice");
        LOAD(create_buffer, "vkCreateBuffer");
        LOAD(destroy_buffer, "vkDestroyBuffer");
        LOAD(allocate_memory, "vkAllocateMemory");
        LOAD(buffer_address, "vkGetBufferDeviceAddress");
        LOAD(cmd_barrier, "vkCmdPipelineBarrier");
        LOAD(cmd_dispatch, "vkCmdDispatch");
        LOAD(cmd_dispatch_indirect, "vkCmdDispatchIndirect");
        LOAD(cmd_begin_render_pass, "vkCmdBeginRenderPass");
        LOAD(cmd_copy_buffer, "vkCmdCopyBuffer");
        LOAD(cmd_copy_buffer_to_image, "vkCmdCopyBufferToImage");
        LOAD(cmd_insert_label, "vkCmdInsertDebugUtilsLabelEXT");
        LOAD(create_shader_module, "vkCreateShaderModule");
        LOAD(destroy_shader_module, "vkDestroyShaderModule");
        LOAD(create_graphics_pipelines, "vkCreateGraphicsPipelines");
        LOAD(destroy_pipeline, "vkDestroyPipeline");
        LOAD(create_set_layout, "vkCreateDescriptorSetLayout");
        LOAD(cmd_bind_pipeline, "vkCmdBindPipeline");
        LOAD(cmd_draw, "vkCmdDraw");
        LOAD(cmd_draw_indirect, "vkCmdDrawIndirect");
        LOAD(cmd_draw_mesh, "vkCmdDrawMeshTasksEXT");
        LOAD(cmd_draw_mesh_indirect, "vkCmdDrawMeshTasksIndirectEXT");
        LOAD(create_compute_pipelines, "vkCreateComputePipelines");
        LOAD(create_pipeline_cache, "vkCreatePipelineCache");
        LOAD(get_pipeline_cache_data, "vkGetPipelineCacheData");
        LOAD(destroy_pipeline_cache, "vkDestroyPipelineCache");
        LOAD(free_memory, "vkFreeMemory");
        LOAD(buffer_requirements, "vkGetBufferMemoryRequirements");
        LOAD(bind_buffer_memory, "vkBindBufferMemory");
        LOAD(create_execution_set, "vkCreateIndirectExecutionSetEXT");
        LOAD(destroy_execution_set, "vkDestroyIndirectExecutionSetEXT");
        LOAD(update_execution_set, "vkUpdateIndirectExecutionSetPipelineEXT");
        LOAD(create_commands_layout, "vkCreateIndirectCommandsLayoutEXT");
        LOAD(destroy_commands_layout, "vkDestroyIndirectCommandsLayoutEXT");
        LOAD(generated_requirements, "vkGetGeneratedCommandsMemoryRequirementsEXT");
        LOAD(cmd_execute_generated, "vkCmdExecuteGeneratedCommandsEXT");
        LOAD(create_pipeline_layout, "vkCreatePipelineLayout");
        LOAD(destroy_pipeline_layout, "vkDestroyPipelineLayout");
        LOAD(create_render_pass, "vkCreateRenderPass");
        LOAD(destroy_render_pass, "vkDestroyRenderPass");
        LOAD(destroy_set_layout, "vkDestroyDescriptorSetLayout");
        LOAD(create_descriptor_pool, "vkCreateDescriptorPool");
        LOAD(destroy_descriptor_pool, "vkDestroyDescriptorPool");
        LOAD(allocate_descriptor_sets, "vkAllocateDescriptorSets");
        LOAD(update_descriptor_sets, "vkUpdateDescriptorSets");
        LOAD(cmd_bind_descriptor_sets, "vkCmdBindDescriptorSets");
        LOAD(create_sampler, "vkCreateSampler");
        LOAD(destroy_sampler, "vkDestroySampler");
        LOAD(create_image, "vkCreateImage");
        LOAD(destroy_image, "vkDestroyImage");
        LOAD(create_image_view, "vkCreateImageView");
        LOAD(destroy_image_view, "vkDestroyImageView");
        executables = NULL;
        if (statistics_wanted())
        {
            executables = (void *)next_gdpa(d, "vkGetPipelineExecutablePropertiesKHR");
            executable_statistics = (void *)next_gdpa(d, "vkGetPipelineExecutableStatisticsKHR");
        }
#undef LOAD
        device.physical = physical;
        int can_bindless = properties.limits.maxBoundDescriptorSets > BINDLESS_SET
            && ask->v12.descriptorIndexing == VK_TRUE
            && ask->v12.descriptorBindingPartiallyBound == VK_TRUE
            && ask->v12.descriptorBindingSampledImageUpdateAfterBind == VK_TRUE
            && ask->v12.descriptorBindingStorageImageUpdateAfterBind == VK_TRUE
            && ask->v12.runtimeDescriptorArray == VK_TRUE
            && ask->v12.shaderSampledImageArrayNonUniformIndexing == VK_TRUE
            && ask->v12.shaderStorageImageArrayNonUniformIndexing == VK_TRUE;
        if (can_bindless)
            device.bindless = bindless_init(d, ask->core.features.samplerAnisotropy == VK_TRUE);
        for (int i = 0; i < EXTRAS; i++)
            if (!strcmp(extras[i].name, VK_EXT_MESH_SHADER_EXTENSION_NAME) && have[i] && ask->extra[i])
                device.mesh = ((VkPhysicalDeviceMeshShaderFeaturesEXT *)ask->extra[i])->meshShader == VK_TRUE
                    && device.cmd_draw_mesh && device.cmd_draw_mesh_indirect;
        for (int i = 0; i < EXTRAS; i++)
            if (!strcmp(extras[i].name, VK_EXT_DEVICE_GENERATED_COMMANDS_EXTENSION_NAME) && have[i] && ask->extra[i])
            {
                int base = ((VkPhysicalDeviceDeviceGeneratedCommandsFeaturesEXT *)ask->extra[i])->deviceGeneratedCommands == VK_TRUE
                    && device.addresses && device.create_execution_set && device.cmd_execute_generated;
                device.generated = base && generated_stages(physical, VK_SHADER_STAGE_COMPUTE_BIT);
                device.generated_graphics = base && generated_stages(physical, VK_SHADER_STAGE_VERTEX_BIT | VK_SHADER_STAGE_FRAGMENT_BIT);
            }
        if (device.generated_graphics && device.create_commands_layout && device.create_pipeline_layout && device.destroy_pipeline_layout)
            first_layout.started = pthread_create(&first_layout.thread, NULL, make_first_layout, NULL) == 0;
        if (!device.cmd_insert_label)
            device.cmd_insert_label = (void *)instance.next_gipa(instance.instance, "vkCmdInsertDebugUtilsLabelEXT");

        report[0] = 0;
        char line[320];
        snprintf(line, sizeof(line), "api %u.%u, %s", VK_API_VERSION_MAJOR(api), VK_API_VERSION_MINOR(api), properties.deviceName);
        say("%s\n", line);
        say("%s\n", device.addresses ? "buffer addresses on" : "buffer addresses OFF");
        say("%s\n", device.bindless ? "bindless on" : "bindless OFF");
        say("%s\n", ask->core.features.shaderInt64 ? "int64 on" : "int64 OFF");
        say("%s\n", ask->v12.shaderBufferInt64Atomics ? "int64 buffer atomics on" : "int64 buffer atomics OFF");
        for (int i = 0; i < EXTRAS; i++)
            say(have[i] && ask->extra[i] ? "%s on\n" : "%s OFF\n", extras[i].name);
        say("%s\n", device.mesh ? "mesh draws on" : "mesh draws OFF");
        say("%s\n", device.generated ? "generated compute commands on" : "generated compute commands OFF");
        pthread_mutex_unlock(&lock);
    }
    for (int i = 0; i < EXTRAS; i++)
        free(ask->extra[i]);
    free(ask);
    return result;
}

static VKAPI_ATTR void VKAPI_CALL DestroyDevice(VkDevice d, const VkAllocationCallbacks *allocator)
{
    pthread_mutex_lock(&lock);
    PFN_vkDestroyDevice destroy = device.key == key_of(d) ? device.destroy_device : NULL;
    if (destroy)
    {
        drop_first_layout();
        for (int i = 0; i < SETS; i++)
            release(&generated[i]);
        if (device.bindless)
            bindless_shutdown(d);
        memset(&device, 0, sizeof(device));
        memset(compute_pipelines, 0, sizeof(compute_pipelines));
        memset(bound_compute, 0, sizeof(bound_compute));
        memset(graphics_pipelines, 0, sizeof(graphics_pipelines));
        memset(bound_graphics, 0, sizeof(bound_graphics));
        memset(buffers, 0, sizeof(buffers));
        memset(mesh_modules, 0, sizeof(mesh_modules));
        memset(mesh_pipelines, 0, sizeof(mesh_pipelines));
        memset(bound, 0, sizeof(bound));
    }
    pthread_mutex_unlock(&lock);
    if (destroy)
        destroy(d, allocator);
}

// ---- instance creation: the API version ---------------------------------------

static VKAPI_ATTR VkResult VKAPI_CALL CreateInstance(const VkInstanceCreateInfo *info, const VkAllocationCallbacks *allocator, VkInstance *out)
{
    VkLayerInstanceCreateInfo *chain = (VkLayerInstanceCreateInfo *)info->pNext;
    while (chain && !(chain->sType == VK_STRUCTURE_TYPE_LOADER_INSTANCE_CREATE_INFO && chain->function == VK_LAYER_LINK_INFO))
        chain = (VkLayerInstanceCreateInfo *)chain->pNext;
    if (!chain)
        return VK_ERROR_INITIALIZATION_FAILED;
    PFN_vkGetInstanceProcAddr next = chain->u.pLayerInfo->pfnNextGetInstanceProcAddr;
    chain->u.pLayerInfo = chain->u.pLayerInfo->pNext;

    uint32_t loader = VK_API_VERSION_1_0;
    PFN_vkEnumerateInstanceVersion version = (PFN_vkEnumerateInstanceVersion)next(NULL, "vkEnumerateInstanceVersion");
    if (version)
        version(&loader);
    VkApplicationInfo app = { .sType = VK_STRUCTURE_TYPE_APPLICATION_INFO, .apiVersion = VK_API_VERSION_1_0 };
    if (info->pApplicationInfo)
        app = *info->pApplicationInfo;
    uint32_t want = loader < MAX_API ? loader : MAX_API;
    if (app.apiVersion < want)
        app.apiVersion = want;
    VkInstanceCreateInfo copy = *info;
    copy.pApplicationInfo = &app;

    PFN_vkCreateInstance create = (PFN_vkCreateInstance)next(NULL, "vkCreateInstance");
    VkResult result = create(&copy, allocator, out);
    if (result != VK_SUCCESS)
        return result;
    pthread_mutex_lock(&lock);
    instance.key = key_of(*out);
    instance.instance = *out;
    instance.api = app.apiVersion;
    instance.next_gipa = next;
    instance.destroy_instance = (PFN_vkDestroyInstance)next(*out, "vkDestroyInstance");
    instance.physical_properties = (PFN_vkGetPhysicalDeviceProperties)next(*out, "vkGetPhysicalDeviceProperties");
    instance.physical_features = (PFN_vkGetPhysicalDeviceFeatures2)next(*out, "vkGetPhysicalDeviceFeatures2");
    instance.device_extensions = (PFN_vkEnumerateDeviceExtensionProperties)next(*out, "vkEnumerateDeviceExtensionProperties");
    instance.physical_properties2 = (PFN_vkGetPhysicalDeviceProperties2)next(*out, "vkGetPhysicalDeviceProperties2");
    instance.memory_properties = (PFN_vkGetPhysicalDeviceMemoryProperties)next(*out, "vkGetPhysicalDeviceMemoryProperties");
    pthread_mutex_unlock(&lock);
    return result;
}

static VKAPI_ATTR void VKAPI_CALL DestroyInstance(VkInstance i, const VkAllocationCallbacks *allocator)
{
    PFN_vkDestroyInstance destroy = instance.key == key_of(i) ? instance.destroy_instance : NULL;
    if (destroy)
        memset(&instance, 0, sizeof(instance));
    if (destroy)
        destroy(i, allocator);
}

// ---- dispatch ------------------------------------------------------------------

static PFN_vkVoidFunction device_hook(const char *name)
{
#define HOOK(fn) if (!strcmp(name, "vk" #fn)) return (PFN_vkVoidFunction)fn
    HOOK(DestroyDevice);
    HOOK(CreateBuffer);
    HOOK(DestroyBuffer);
    HOOK(AllocateMemory);
    HOOK(CmdDispatch);
    HOOK(CmdDispatchIndirect);
    HOOK(CmdBeginRenderPass);
    HOOK(CmdCopyBuffer);
    HOOK(CmdCopyBufferToImage);
    HOOK(CreateShaderModule);
    HOOK(DestroyShaderModule);
    HOOK(CreateGraphicsPipelines);
    HOOK(CreateComputePipelines);
    HOOK(DestroyPipeline);
    HOOK(CreateDescriptorSetLayout);
    HOOK(CreatePipelineLayout);
    HOOK(CreateRenderPass);
    HOOK(DestroyRenderPass);
    HOOK(CreateImage);
    HOOK(DestroyImage);
    HOOK(CmdBindPipeline);
    HOOK(CmdDraw);
    HOOK(CmdDrawIndirect);
    HOOK(CmdPipelineBarrier);
    if (!strcmp(name, "vkCmdInsertDebugUtilsLabelEXT")) return (PFN_vkVoidFunction)CmdInsertDebugUtilsLabel;
#undef HOOK
    return NULL;
}

EXPORT VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL xdv_GetDeviceProcAddr(VkDevice d, const char *name);

EXPORT VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL xdv_GetInstanceProcAddr(VkInstance i, const char *name)
{
    if (!strcmp(name, "vkGetInstanceProcAddr")) return (PFN_vkVoidFunction)xdv_GetInstanceProcAddr;
    if (!strcmp(name, "vkGetDeviceProcAddr")) return (PFN_vkVoidFunction)xdv_GetDeviceProcAddr;
    if (!strcmp(name, "vkCreateInstance")) return (PFN_vkVoidFunction)CreateInstance;
    if (!strcmp(name, "vkDestroyInstance")) return (PFN_vkVoidFunction)DestroyInstance;
    if (!strcmp(name, "vkCreateDevice")) return (PFN_vkVoidFunction)CreateDevice;
    PFN_vkVoidFunction hook = device_hook(name);
    if (hook)
        return hook;
    return i && instance.key == key_of(i) ? instance.next_gipa(i, name) : NULL;
}

EXPORT VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL xdv_GetDeviceProcAddr(VkDevice d, const char *name)
{
    if (!strcmp(name, "vkGetDeviceProcAddr")) return (PFN_vkVoidFunction)xdv_GetDeviceProcAddr;
    if (device.key != key_of(d))
        return NULL;
    PFN_vkVoidFunction hook = device_hook(name);
    if (hook && !strcmp(name, "vkCmdInsertDebugUtilsLabelEXT"))
        return hook;
    if (hook && device.next_gdpa(d, name))
        return hook;
    return device.next_gdpa(d, name);
}

// ---- for the app ---------------------------------------------------------------

/// SDL 3.2's buffer: SDL_GPUBuffer is a VulkanBufferContainer, whose first field is the active
/// VulkanBuffer { VulkanBufferContainer *container; Uint32 containerIndex; VkBuffer buffer; … }.
typedef struct { void *container; uint32_t index; VkBuffer buffer; } SdlBuffer;

/// The GPU address of an SDL_GPUBuffer made with storage usage, or of an SDL_GPUTransferBuffer
/// (a VulkanBufferContainer as well), or 0. Ask every frame: SDL
/// swaps the buffer underneath when it cycles or defragments, and the address changes with it.
EXPORT uint64_t xdv_address(void *sdl)
{
    if (!sdl)
        return 0;
    SdlBuffer *active = *(SdlBuffer **)sdl;
    if (!active || active->container != sdl)
        return 0;
    pthread_mutex_lock(&lock);
    uint64_t *slot = device.addresses ? find_buffer((uint64_t)active->buffer, 0) : NULL;
    uint64_t address = 0;
    if (slot)
    {
        if (!*slot)
        {
            VkBufferDeviceAddressInfo info = { .sType = VK_STRUCTURE_TYPE_BUFFER_DEVICE_ADDRESS_INFO, .buffer = active->buffer };
            *slot = device.buffer_address(device.device, &info);
        }
        address = *slot;
        device.handed_out |= address != 0;
    }
    pthread_mutex_unlock(&lock);
    return address;
}

/// What the device was made with, one line each.
EXPORT const char *xdv_report(void) { return report; }

/// Copies `driver` into out[24]; 0 before there is a device.
EXPORT int xdv_driver(unsigned char *out)
{
    memcpy(out, driver, sizeof driver);
    return device.key != NULL;
}

/// Whether the layer is in the device chain (it saw vkCreateDevice).
EXPORT int xdv_active(void) { return device.key != NULL; }

/// Whether storage buffers have GPU addresses (bufferDeviceAddress is on).
EXPORT int xdv_addresses(void) { return device.addresses; }

/// Whether mesh shaders are on: a "vertex" shader whose SPIR-V is a mesh entry point runs as one.
EXPORT int xdv_mesh(void) { return device.mesh; }

/// The VkPipeline inside an SDL_GPUComputePipeline, or 0. SDL's struct holds it among its first fields; the one of them
/// this layer saw made as a compute pipeline is it.
EXPORT uint64_t xdv_pipeline(void *sdl)
{
    if (!sdl)
        return 0;
    for (int k = 0; k < 6; k++)
    {
        uint64_t field = ((uint64_t *)sdl)[k];
        if (field && has(compute_pipelines, field))
            return field;
    }
    return 0;
}

/// Whether generated compute commands are on ("xdv:generate").
EXPORT int xdv_generated(void) { return device.generated; }

/// Whether generated graphics commands are on (xdv_draw_make, "xdv:draw").
EXPORT int xdv_generated_graphics(void) { return device.generated_graphics; }

/// The VkPipeline inside an SDL_GPUGraphicsPipeline, or 0.
EXPORT uint64_t xdv_graphics_pipeline(void *sdl)
{
    if (!sdl)
        return 0;
    for (int k = 0; k < 6; k++)
    {
        uint64_t field = ((uint64_t *)sdl)[k];
        if (field && has(graphics_pipelines, field))
            return field;
    }
    return 0;
}

/// Whether the global bindless descriptor set (set 4) is active.
EXPORT int xdv_bindless(void) { return device.bindless; }

/// SDL 3.2's texture: SDL_GPUTexture is a VulkanTextureContainer { TextureCommonHeader header (40 bytes); VulkanTexture *activeTexture; ... }
/// and VulkanTexture is { VulkanTextureContainer *container; Uint32 containerIndex; ...; VkImage image (offset 24); ... }.
typedef struct { uint8_t header[40]; void *activeTexture; } SdlTextureContainer;
typedef struct { void *container; uint32_t containerIndex; uint32_t pad; void *usedRegion; VkImage image; } SdlTexture;

/// Finds the tracked ImageEntry for an SDL_GPUTexture (SDL 3.2's VulkanTextureContainer -> activeTexture -> VkImage).
/// Called with `lock` held.
static ImageEntry *find_sdl_image_locked(void *sdl)
{
    if (!sdl || !device.bindless)
        return NULL;
    SdlTexture *active = (SdlTexture *)((SdlTextureContainer *)sdl)->activeTexture;
    if (!active || active->container != sdl)
        return NULL;
    return active->image ? find_image((uint64_t)active->image, 0) : NULL;
}

// kind: 0 = sampled 2D (binding 0), 1 = storage 2D (binding 2), 2 = sampled 2D array (binding 3).
static uint32_t register_bindless(void *sdl, int kind)
{
    if (!sdl || !device.bindless)
        return 0;
    int storage = kind == 1;
    int array = kind == 2;
    pthread_mutex_lock(&lock);
    ImageEntry *e = find_sdl_image_locked(sdl);
    if (!e)
    {
        pthread_mutex_unlock(&lock);
        return 0;
    }
    uint32_t existing = storage ? e->storage_slot : (array ? e->array_slot : e->sampled_slot);
    if (existing)
    {
        pthread_mutex_unlock(&lock);
        return existing;
    }
    VkImageUsageFlags need = storage ? VK_IMAGE_USAGE_STORAGE_BIT : VK_IMAGE_USAGE_SAMPLED_BIT;
    if (!(e->usage & need))
    {
        pthread_mutex_unlock(&lock);
        return 0;
    }
    uint8_t *used = storage ? storage_used : (array ? array_used : sampled_used);
    uint32_t *cursor = storage ? &storage_cursor : (array ? &array_cursor : &sampled_cursor);
    uint32_t slot = alloc_bindless_slot(used, cursor);
    if (!slot)
    {
        pthread_mutex_unlock(&lock);
        return 0;
    }
    VkImageViewCreateInfo view_info = {
        .sType = VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO,
        .image = (VkImage)e->image,
        .viewType = array ? VK_IMAGE_VIEW_TYPE_2D_ARRAY : VK_IMAGE_VIEW_TYPE_2D,
        .format = e->format,
        .subresourceRange = {
            .aspectMask = storage ? VK_IMAGE_ASPECT_COLOR_BIT : aspect_for(e->format),
            .baseMipLevel = 0,
            .levelCount = storage ? 1 : e->mip_levels,
            .baseArrayLayer = 0,
            .layerCount = array ? (e->array_layers ? e->array_layers : 1) : 1,
        },
    };
    VkImageView view = VK_NULL_HANDLE;
    if (device.create_image_view(device.device, &view_info, NULL, &view) != VK_SUCCESS)
    {
        used[slot] = 0;
        pthread_mutex_unlock(&lock);
        return 0;
    }
    VkDescriptorImageInfo img_info = {
        .imageView = view,
        .imageLayout = storage ? VK_IMAGE_LAYOUT_GENERAL : VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
    };
    VkWriteDescriptorSet write = {
        .sType = VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET,
        .dstSet = device.bindless_set,
        .dstBinding = storage ? 2 : (array ? 3 : 0),
        .dstArrayElement = slot,
        .descriptorCount = 1,
        .descriptorType = storage ? VK_DESCRIPTOR_TYPE_STORAGE_IMAGE : VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE,
        .pImageInfo = &img_info,
    };
    device.update_descriptor_sets(device.device, 1, &write, 0, NULL);
    if (storage)
    {
        e->storage_view = view;
        e->storage_slot = slot;
    }
    else if (array)
    {
        e->array_view = view;
        e->array_slot = slot;
    }
    else
    {
        e->sampled_view = view;
        e->sampled_slot = slot;
    }
    pthread_mutex_unlock(&lock);
    return slot;
}

/// Registers an SDL_GPUTexture in the global bindless sampled-image table (set 4, binding 0). Returns 1..4095, or 0.
EXPORT uint32_t xdv_bindless_sampled(void *sdl) { return register_bindless(sdl, 0); }

/// Registers an SDL_GPUTexture in the global bindless storage-image table (set 4, binding 2). Returns 1..4095, or 0.
EXPORT uint32_t xdv_bindless_storage(void *sdl) { return register_bindless(sdl, 1); }

/// Registers a layered SDL_GPUTexture in the global bindless sampled 2D-array table (set 4, binding 3). Returns 1..4095, or 0.
EXPORT uint32_t xdv_bindless_sampled_array(void *sdl) { return register_bindless(sdl, 2); }

/// Transitions an SDL_GPUTexture to SHADER_READ_ONLY_OPTIMAL (storage=0) or GENERAL (storage=1) if not already there.
static void bindless_ready(VkCommandBuffer b, const char *args)
{
    if (!device.bindless)
        return;
    unsigned long long ptr = 0;
    int storage = 0;
    if (sscanf(args, "%llx %d", &ptr, &storage) != 2 || !ptr)
        return;
    VkImageLayout target = storage ? VK_IMAGE_LAYOUT_GENERAL : VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL;
    VkImage img = VK_NULL_HANDLE;
    VkImageLayout old_layout = VK_IMAGE_LAYOUT_UNDEFINED;
    VkImageAspectFlags aspect = VK_IMAGE_ASPECT_COLOR_BIT;
    uint32_t mips = 1;
    uint32_t layers = 1;
    pthread_mutex_lock(&lock);
    ImageEntry *e = find_sdl_image_locked((void *)(uintptr_t)ptr);
    if (e && e->layout != target)
    {
        img = (VkImage)e->image;
        old_layout = e->layout;
        aspect = storage ? VK_IMAGE_ASPECT_COLOR_BIT : aspect_for(e->format);
        mips = e->mip_levels;
        layers = e->array_layers ? e->array_layers : 1;
        e->layout = target;
    }
    pthread_mutex_unlock(&lock);
    if (!img)
        return;
    VkImageMemoryBarrier imb = {
        .sType = VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER,
        .srcAccessMask = VK_ACCESS_MEMORY_WRITE_BIT,
        .dstAccessMask = storage ? (VK_ACCESS_SHADER_READ_BIT | VK_ACCESS_SHADER_WRITE_BIT) : VK_ACCESS_SHADER_READ_BIT,
        .oldLayout = old_layout,
        .newLayout = target,
        .srcQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED,
        .dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED,
        .image = img,
        .subresourceRange = {
            .aspectMask = aspect,
            .baseMipLevel = 0,
            .levelCount = mips,
            .baseArrayLayer = 0,
            .layerCount = layers,
        },
    };
    device.cmd_barrier(b, VK_PIPELINE_STAGE_ALL_COMMANDS_BIT, VK_PIPELINE_STAGE_ALL_COMMANDS_BIT, 0, 0, NULL, 0, NULL, 1, &imb);
}
