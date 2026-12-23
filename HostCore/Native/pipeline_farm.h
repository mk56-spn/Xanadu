// The pipeline farm: pipelines built side by side in processes of their own (pipeline_worker.c). NVIDIA's compiler
// takes a lock a process shares, so however many threads ask, two or three pipelines are built at once; a process each
// builds as many as there are cores. A worker builds a job through a pipeline cache and writes the cache to the job's
// file (xdv_cache_file), and the pipeline is then made here from that file, which the driver only reads.
//
// Workers start when they are first wanted (xdv_farm_start, or a pipeline to build while another is being built here) and
// are let go once idle for a while. One pipeline on its own is built here: a worker takes longer to start than most take
// to build. So is one whose worker dies, hangs or can't build it.

#include <fcntl.h>
#include <dlfcn.h>
#include <errno.h>
#include <signal.h>
#include <spawn.h>
#include <stdio.h>
#include <sys/socket.h>
#include <sys/time.h>
#include <sys/wait.h>
#include <time.h>
#include <unistd.h>
#include "pipeline_jobs.h"

#define FARM_MOST 32
// The longest a worker may take over one pipeline (1 or 2 s at most so far): past it, it hangs, and goes as a dead one does.
#define FARM_ANSWER_SECONDS 20
// Not long: a worker's device keeps the driver from raising the clock (GpuWake.cs).
#define FARM_IDLE_SECONDS 1

extern char **environ;

static struct
{
    pthread_mutex_t lock;
    pthread_cond_t freed;
    int most;                // workers it may have; 0: off
    int alive;               // workers running
    int idle[FARM_MOST];     // the sockets of those with nothing to do
    int idles;
    pid_t pids[FARM_MOST];   // by slot, to reap
    int sockets[FARM_MOST];
    int here;                // whether a pipeline is being built in this process
    int watching;            // a thread lets the idle ones go
    time_t used;
} farm = { .lock = PTHREAD_MUTEX_INITIALIZER, .freed = PTHREAD_COND_INITIALIZER };

static int farm_on(void) { return farm.most > 0; }

/// What the app's handles were made from: shader modules, set layouts, pipeline layouts, render passes.
static Slot farm_modules[HANDLES], farm_sets[HANDLES], farm_layouts[HANDLES], farm_passes[HANDLES];

static void farm_keep(Slot *table, uint64_t handle, Bytes *made)
{
    Bytes *kept = malloc(sizeof *kept);
    *kept = *made;
    Bytes *old = (Bytes *)(uintptr_t)value_of(table, handle);
    put(table, handle, (uint64_t)(uintptr_t)kept);
    if (old)
    {
        free(old->data);
        free(old);
    }
}

static void farm_forget(Slot *table, uint64_t handle)
{
    Bytes *old = (Bytes *)(uintptr_t)value_of(table, handle);
    drop(table, handle);
    if (old)
    {
        free(old->data);
        free(old);
    }
}

/// Writes what `handle` was made from into `b`; 0 when it isn't known.
static int farm_write(Bytes *b, Slot *table, uint64_t handle)
{
    Bytes *kept = (Bytes *)(uintptr_t)value_of(table, handle);
    if (!kept)
        return 0;
    write_bytes(b, kept->data, kept->size);
    return 1;
}

static void farm_saw_module(VkShaderModule module, const VkShaderModuleCreateInfo *info)
{
    Bytes b = {0};
    write_items(&b, info->pCode, info->codeSize, 1);
    farm_keep(farm_modules, (uint64_t)module, &b);
}

static void farm_saw_set(VkDescriptorSetLayout set, const VkDescriptorSetLayoutCreateInfo *info)
{
    if (info->pNext)
        return;
    Bytes b = {0};
    write_count(&b, info->flags);
    write_items(&b, info->pBindings, info->bindingCount, sizeof *info->pBindings);
    farm_keep(farm_sets, (uint64_t)set, &b);
}

static void farm_saw_layout(VkPipelineLayout layout, const VkPipelineLayoutCreateInfo *info)
{
    Bytes b = {0};
    write_count(&b, info->setLayoutCount);
    for (uint32_t i = 0; i < info->setLayoutCount; i++)
        if (!farm_write(&b, farm_sets, (uint64_t)info->pSetLayouts[i]))
        {
            free(b.data);
            return;
        }
    write_items(&b, info->pPushConstantRanges, info->pushConstantRangeCount, sizeof *info->pPushConstantRanges);
    farm_keep(farm_layouts, (uint64_t)layout, &b);
}

static void farm_saw_pass(VkRenderPass pass, const VkRenderPassCreateInfo *info)
{
    if (info->pNext || info->subpassCount != 1)
        return;
    const VkSubpassDescription *s = info->pSubpasses;
    Bytes b = {0};
    write_count(&b, info->flags);
    write_items(&b, info->pAttachments, info->attachmentCount, sizeof *info->pAttachments);
    write_items(&b, info->pDependencies, info->dependencyCount, sizeof *info->pDependencies);
    write_bytes(&b, s, sizeof *s);
    write_items(&b, s->pInputAttachments, s->inputAttachmentCount, sizeof(VkAttachmentReference));
    write_items(&b, s->pColorAttachments, s->colorAttachmentCount, sizeof(VkAttachmentReference));
    write_items(&b, s->pResolveAttachments, s->colorAttachmentCount, sizeof(VkAttachmentReference));
    write_items(&b, s->pDepthStencilAttachment, s->pDepthStencilAttachment ? 1 : 0, sizeof(VkAttachmentReference));
    write_items(&b, s->pPreserveAttachments, s->preserveAttachmentCount, sizeof(uint32_t));
    farm_keep(farm_passes, (uint64_t)pass, &b);
}

static int farm_stage(Bytes *b, const VkPipelineShaderStageCreateInfo *stage)
{
    if (stage->pNext || stage->pSpecializationInfo)
        return 0;
    write_bytes(b, stage, sizeof *stage);
    write_text(b, stage->pName);
    return farm_write(b, farm_modules, (uint64_t)stage->module);
}

static int farm_compute(Bytes *b, const char *path, const VkComputePipelineCreateInfo *info)
{
    write_count(b, JOB_COMPUTE);
    write_text(b, path);
    write_count(b, info->flags);
    return !info->pNext && farm_write(b, farm_layouts, (uint64_t)info->layout) && farm_stage(b, &info->stage);
}

static int farm_graphics(Bytes *b, const char *path, const VkGraphicsPipelineCreateInfo *info)
{
    const VkPipelineVertexInputStateCreateInfo *input = info->pVertexInputState;
    const VkPipelineInputAssemblyStateCreateInfo *assembly = info->pInputAssemblyState;
    const VkPipelineViewportStateCreateInfo *viewport = info->pViewportState;
    const VkPipelineRasterizationStateCreateInfo *raster = info->pRasterizationState;
    const VkPipelineMultisampleStateCreateInfo *samples = info->pMultisampleState;
    const VkPipelineDepthStencilStateCreateInfo *depth = info->pDepthStencilState;
    const VkPipelineColorBlendStateCreateInfo *blend = info->pColorBlendState;
    const VkPipelineDynamicStateCreateInfo *dynamic = info->pDynamicState;
    // SDL gives every state but tessellation; anything else is built here.
    if (info->pNext || info->pTessellationState || !input || !assembly || !viewport || !raster || !samples || !depth || !blend || !dynamic
        || input->pNext || assembly->pNext || viewport->pNext || raster->pNext || samples->pNext || depth->pNext || blend->pNext || dynamic->pNext)
        return 0;
    write_count(b, JOB_GRAPHICS);
    write_text(b, path);
    write_count(b, info->flags);
    if (!farm_write(b, farm_layouts, (uint64_t)info->layout))
        return 0;
    if (!farm_write(b, farm_passes, (uint64_t)info->renderPass))
        return 0;
    write_count(b, info->stageCount);
    for (uint32_t i = 0; i < info->stageCount; i++)
        if (!farm_stage(b, &info->pStages[i]))
            return 0;
    write_bytes(b, input, sizeof *input);
    write_items(b, input->pVertexBindingDescriptions, input->vertexBindingDescriptionCount, sizeof(VkVertexInputBindingDescription));
    write_items(b, input->pVertexAttributeDescriptions, input->vertexAttributeDescriptionCount, sizeof(VkVertexInputAttributeDescription));
    write_bytes(b, assembly, sizeof *assembly);
    write_bytes(b, viewport, sizeof *viewport);
    write_items(b, viewport->pViewports, viewport->viewportCount, sizeof(VkViewport));
    write_items(b, viewport->pScissors, viewport->scissorCount, sizeof(VkRect2D));
    write_bytes(b, raster, sizeof *raster);
    write_bytes(b, samples, sizeof *samples);
    write_items(b, samples->pSampleMask, ((uint32_t)samples->rasterizationSamples + 31) / 32, sizeof(VkSampleMask));
    write_bytes(b, depth, sizeof *depth);
    write_bytes(b, blend, sizeof *blend);
    write_items(b, blend->pAttachments, blend->attachmentCount, sizeof(VkPipelineColorBlendAttachmentState));
    write_bytes(b, dynamic, sizeof *dynamic);
    write_items(b, dynamic->pDynamicStates, dynamic->dynamicStateCount, sizeof(VkDynamicState));
    return 1;
}

static int farm_all(int fd, void *data, size_t size, int sending)
{
    uint8_t *at = data;
    while (size)
    {
        ssize_t done = sending ? send(fd, at, size, MSG_NOSIGNAL) : recv(fd, at, size, 0);
        if (done < 0 && errno == EINTR)
            continue;
        if (done <= 0)
            return 0;
        at += done;
        size -= (size_t)done;
    }
    return 1;
}

/// Starts one worker (with farm.lock held): the program beside this library, on a socket for its stdin.
static int farm_hire(void)
{
    Dl_info here;
    char program[1024];
    if (!dladdr((void *)farm_hire, &here) || !here.dli_fname)
        return 0;
    snprintf(program, sizeof program - 32, "%s", here.dli_fname);
    char *slash = strrchr(program, '/');
    strcpy(slash ? slash + 1 : program, "xanadu_pipelines");
    int ends[2], slot = 0;
    while (slot < FARM_MOST && farm.pids[slot])
        slot++;
    if (slot == FARM_MOST || socketpair(AF_UNIX, SOCK_STREAM | SOCK_CLOEXEC, 0, ends) != 0)
        return 0;
    posix_spawn_file_actions_t actions;
    posix_spawn_file_actions_init(&actions);
    posix_spawn_file_actions_adddup2(&actions, ends[1], 0);
    posix_spawn_file_actions_addopen(&actions, 1, "/dev/null", O_WRONLY, 0);
    char *arguments[] = { program, NULL };
    pid_t pid = 0;
    int failed = posix_spawn(&pid, program, &actions, NULL, arguments, environ);
    posix_spawn_file_actions_destroy(&actions);
    close(ends[1]);
    if (failed)
    {
        close(ends[0]);
        return 0;
    }
    struct timeval most = { .tv_sec = FARM_ANSWER_SECONDS };
    setsockopt(ends[0], SOL_SOCKET, SO_RCVTIMEO, &most, sizeof most);
    farm.pids[slot] = pid;
    farm.sockets[slot] = ends[0];
    farm.idle[farm.idles++] = ends[0];
    farm.alive++;
    return 1;
}

/// Lets the worker on `fd` go (with farm.lock held): it ends at the end of its input. Its pid, to reap without the lock.
static pid_t farm_fire(int fd)
{
    for (int i = 0; i < FARM_MOST; i++)
        if (farm.pids[i] && farm.sockets[i] == fd)
        {
            pid_t pid = farm.pids[i];
            close(fd);
            farm.pids[i] = 0;
            farm.alive--;
            return pid;
        }
    return 0;
}

static void farm_reap(pid_t pid)
{
    while (pid > 0 && waitpid(pid, NULL, 0) < 0 && errno == EINTR) { }
}

static void *farm_watch(void *unused)
{
    (void)unused;
    for (;;)
    {
        sleep(1);
        pthread_mutex_lock(&farm.lock);
        if (farm.idles == farm.alive && time(NULL) - farm.used >= FARM_IDLE_SECONDS)
        {
            pid_t gone[FARM_MOST];
            int count = 0;
            while (farm.idles)
                gone[count++] = farm_fire(farm.idle[--farm.idles]);
            farm.watching = 0;
            pthread_mutex_unlock(&farm.lock);
            while (count)
                farm_reap(gone[--count]);
            return NULL;
        }
        pthread_mutex_unlock(&farm.lock);
    }
}

/// How many pipelines the farm builds at once; 0 (the default) builds every one here.
EXPORT void xdv_farm(int workers) { farm.most = workers > FARM_MOST ? FARM_MOST : workers; }

/// Starts the workers now, for a launch that knows it will want them: the first has a device in a fifth of a second, each other 60 ms after the one before.
EXPORT void xdv_farm_start(void)
{
    pthread_mutex_lock(&farm.lock);
    farm.used = time(NULL);
    while (farm.alive < farm.most && farm_hire()) { }
    pthread_t thread;
    if (farm.alive && !farm.watching && pthread_create(&thread, NULL, farm_watch, NULL) == 0)
    {
        pthread_detach(thread);
        farm.watching = 1;
    }
    pthread_mutex_unlock(&farm.lock);
}

/// Hires a worker and lets it go at once: a device opens and closes, which has the driver raise a clock it lowered.
/// Waits for it to end.
EXPORT void xdv_wake(void)
{
    pthread_mutex_lock(&farm.lock);
    pid_t gone = farm_hire() ? farm_fire(farm.idle[--farm.idles]) : 0;
    pthread_mutex_unlock(&farm.lock);
    farm_reap(gone);
}

/// Has a worker build `job` and write its cache file; 0 when none could, and it is to be built here.
static int farm_build(Bytes *job)
{
    xdv_farm_start();
    pthread_mutex_lock(&farm.lock);
    while (!farm.idles && farm.alive)
        pthread_cond_wait(&farm.freed, &farm.lock);
    int fd = farm.idles ? farm.idle[--farm.idles] : -1;
    pthread_mutex_unlock(&farm.lock);
    if (fd < 0)
        return 0;
    uint64_t size = job->size;
    int32_t result = -1;
    int alive = farm_all(fd, &size, sizeof size, 1) && farm_all(fd, job->data, job->size, 1) && farm_all(fd, &result, sizeof result, 0);
    pid_t dead = 0;
    pthread_mutex_lock(&farm.lock);
    if (alive)
        farm.idle[farm.idles++] = fd;
    else if ((dead = farm_fire(fd)))
        kill(dead, SIGKILL);
    farm.used = time(NULL);
    // The last worker gone frees every waiter to build here.
    if (farm.alive)
        pthread_cond_signal(&farm.freed);
    else
        pthread_cond_broadcast(&farm.freed);
    pthread_mutex_unlock(&farm.lock);
    farm_reap(dead);
    return alive && result == 0;
}

/// Builds a pipeline whose cache file isn't there yet in the farm, so that making it here only reads the file. 1 when it
/// is this process's one to build itself: farm_built is to be told once it is.
static int farm_ahead(const char *path, const VkComputePipelineCreateInfo *compute, const VkGraphicsPipelineCreateInfo *graphics)
{
    if (!farm.most || access(path, R_OK) == 0)
        return 0;
    pthread_mutex_lock(&farm.lock);
    int here = !farm.here && !farm.alive;
    farm.here |= here;
    pthread_mutex_unlock(&farm.lock);
    if (here)
        return 1;
    Bytes job = {0};
    if (compute ? farm_compute(&job, path, compute) : farm_graphics(&job, path, graphics))
        farm_build(&job);
    free(job.data);
    return 0;
}

static void farm_built(void)
{
    pthread_mutex_lock(&farm.lock);
    farm.here = 0;
    pthread_mutex_unlock(&farm.lock);
}
