// What the driver says about each pipeline it compiles (VK_KHR_pipeline_executable_properties):
// registers, binary size, local memory (spills) and whatever else it reports. On with
// XANADU_GPU_STATS=1; included by device_layer.c, which asks for it at pipeline creation.
// The app names what it is about to create (xdv_naming, per thread), so a line says whose it is.

static __thread char naming[128];
static PFN_vkGetPipelineExecutablePropertiesKHR executables;
static PFN_vkGetPipelineExecutableStatisticsKHR executable_statistics;

// Ring of formatted stat lines for the shader IDE (xdv_read_stats), protected by stats_lock.
static pthread_mutex_t stats_lock = PTHREAD_MUTEX_INITIALIZER;
static char stats_ring[64 * 1024];
static int stats_len;

static int statistics_wanted(void)
{
    const char *set = getenv("XANADU_GPU_STATS");
    return set && (!strcmp(set, "1") || !strcmp(set, "ide"));
}

static int statistics_print(void)
{
    const char *set = getenv("XANADU_GPU_STATS");
    return set && !strcmp(set, "1");
}

/// One line per executable (stage) of a pipeline made with CAPTURE_STATISTICS.
static void print_statistics(VkDevice d, VkPipeline pipeline)
{
    if (!executables || !executable_statistics)
        return;
    VkPipelineInfoKHR info = { .sType = VK_STRUCTURE_TYPE_PIPELINE_INFO_KHR, .pipeline = pipeline };
    VkPipelineExecutablePropertiesKHR stages[8];
    uint32_t count = 8;
    for (uint32_t i = 0; i < count; i++)
        stages[i] = (VkPipelineExecutablePropertiesKHR){ .sType = VK_STRUCTURE_TYPE_PIPELINE_EXECUTABLE_PROPERTIES_KHR };
    if (executables(d, &info, &count, stages) < 0)
        return;
    int do_print = statistics_print();
    for (uint32_t i = 0; i < count; i++)
    {
        VkPipelineExecutableStatisticKHR all[32];
        uint32_t n = 32;
        for (uint32_t s = 0; s < n; s++)
            all[s] = (VkPipelineExecutableStatisticKHR){ .sType = VK_STRUCTURE_TYPE_PIPELINE_EXECUTABLE_STATISTIC_KHR };
        VkPipelineExecutableInfoKHR which = { .sType = VK_STRUCTURE_TYPE_PIPELINE_EXECUTABLE_INFO_KHR, .pipeline = pipeline, .executableIndex = i };
        if (executable_statistics(d, &which, &n, all) < 0)
            continue;
        char line[1024];
        int at = snprintf(line, sizeof(line), "%s\t%s", naming[0] ? naming : "(unnamed)", stages[i].name);
        for (uint32_t s = 0; s < n && at < (int)sizeof(line) - 64; s++)
        {
            VkPipelineExecutableStatisticValueKHR v = all[s].value;
            double value = all[s].format == VK_PIPELINE_EXECUTABLE_STATISTIC_FORMAT_BOOL32_KHR ? v.b32
                : all[s].format == VK_PIPELINE_EXECUTABLE_STATISTIC_FORMAT_INT64_KHR ? (double)v.i64
                : all[s].format == VK_PIPELINE_EXECUTABLE_STATISTIC_FORMAT_UINT64_KHR ? (double)v.u64
                : v.f64;
            // NVIDIA writes only the low half of its memory sizes' 64 bits.
            if (strstr(all[s].name, "Memory Size"))
                value = (double)(uint32_t)v.u64;
            at += snprintf(line + at, sizeof(line) - at, "\t%s=%.10g", all[s].name, value);
        }
        pthread_mutex_lock(&stats_lock);
        if (stats_len + at + 2 < (int)sizeof(stats_ring))
        {
            memcpy(stats_ring + stats_len, line, (size_t)at);
            stats_len += at;
            stats_ring[stats_len++] = '\n';
            stats_ring[stats_len] = 0;
        }
        pthread_mutex_unlock(&stats_lock);
        if (do_print)
            printf("GPU stats: %s\n", line);
    }
    naming[0] = 0;
    if (do_print)
        fflush(stdout);
}

/// Names the pipelines this thread creates next.
__attribute__((visibility("default"))) void xdv_naming(const char *name)
{
    snprintf(naming, sizeof(naming), "%s", name ? name : "");
}

/// Drains captured pipeline statistics lines into out (NUL-terminated); returns bytes written.
__attribute__((visibility("default"))) int xdv_read_stats(char *out, int cap)
{
    if (!out || cap <= 1)
        return 0;
    pthread_mutex_lock(&stats_lock);
    int n = stats_len < cap - 1 ? stats_len : cap - 1;
    if (n > 0)
        memcpy(out, stats_ring, (size_t)n);
    out[n] = 0;
    stats_len = 0;
    pthread_mutex_unlock(&stats_lock);
    return n;
}
