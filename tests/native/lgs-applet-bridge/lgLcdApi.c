/*
 * Local LgLcdApi compatibility layer for original Logitech LCD applets.
 *
 * This DLL does NOT talk to hardware, LCore or the Logitech SDK. It only exposes the
 * GetInterface(int) function table that old applets expect and forwards the slots they use
 * to the shim hosted inside the running g19control.exe over a local named pipe.
 *
 * No file in the Logitech installation is replaced. The proof runner points the x86 CLSID
 * ServerBinary registry value at this DLL for the duration of the test and restores it.
 */
#include <windows.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <wchar.h>

#define IPC_MAGIC 0x4731394Cu
#define IPC_HEADER 12
#define IPC_KEYED_FLAG 0x80000000u
#define IPC_RESPONSE_HEADER 20
#define IPC_MAX_PAYLOAD (320 * 240 * 4 + 16)
#define DEFAULT_PIPE_NAME L"\\\\.\\pipe\\G19Control.LgsApplet"

/* A device-free probe can override the pipe so it never competes with a running host. */
#define PIPE_NAME_ENV "G19_LGS_PIPE_NAME"

#define LGS_OK 0u
#define LGS_ERR_INVALID 87u
#define LGS_ERR_NO_SERVICE 1062u

enum request_code {
    REQ_INIT = 1,
    REQ_DEINIT,
    REQ_CONNECT,
    REQ_OPEN,
    REQ_CLOSE,
    REQ_DISCONNECT,
    REQ_READ_BUTTONS,
    REQ_UPDATE_BITMAP,
    REQ_SET_FOREGROUND,
    REQ_DIAGNOSTICS,
    REQ_CONFIGURE_AVAILABLE
};

/* The host may answer a frame with these bits. Applets poll UpdateBitmap continuously, so the
 * response is the only reliable way to hand host-side events back without a second pipe. The key
 * mask is the SDK state of the active applet's buttons; Settings has no SDK bit and is omitted. */
#define IPC_CONFIGURE_REQUESTED_FLAG 0x80000000u
#define IPC_BUTTON_MASK_FLAG 0x40000000u
#define IPC_BUTTON_MASK_VALUE 0x0000FFFFu

static uint32_t put_u32(unsigned char* p, uint32_t v)
{
    p[0] = (unsigned char)v;
    p[1] = (unsigned char)(v >> 8);
    p[2] = (unsigned char)(v >> 16);
    p[3] = (unsigned char)(v >> 24);
    return v;
}

static uint32_t get_u32(const unsigned char* p)
{
    return (uint32_t)p[0] | ((uint32_t)p[1] << 8) | ((uint32_t)p[2] << 16) | ((uint32_t)p[3] << 24);
}

/* The pipe is resolved once: an override must not change between a header and its payload. */
static const wchar_t* pipe_name(void)
{
    static wchar_t name[512];
    static int resolved;
    const char* override;

    if (resolved)
        return name;

    override = getenv(PIPE_NAME_ENV);
    if (override != NULL && override[0] != '\0'
        && MultiByteToWideChar(CP_UTF8, 0, override, -1, name, 512) > 0)
    {
        resolved = 1;
        return name;
    }
    wcscpy(name, DEFAULT_PIPE_NAME);
    resolved = 1;
    return name;
}

/* The SDK context fields are pointers on both architectures; reading them as int slots worked
 * on x86 but truncates handles on x64. Byte offsets keep one bridge source for both DLLs. */
#ifdef _WIN64
#define CONNECT_CONFIGURE_CB_OFFSET 16u
#define CONNECT_CONFIGURE_CTX_OFFSET 24u
#define CONNECT_CONNECTION_OFFSET 32u
#define CONNECT_NOTIFY_CB_OFFSET 48u
#define CONNECT_NOTIFY_CTX_OFFSET 56u
#define OPEN_SOFTBUTTON_CB_OFFSET 8u
#define OPEN_SOFTBUTTON_CTX_OFFSET 16u
#define OPEN_DEVICE_OFFSET 24u
#else
#define CONNECT_CONFIGURE_CB_OFFSET 12u
#define CONNECT_CONFIGURE_CTX_OFFSET 16u
#define CONNECT_CONNECTION_OFFSET 20u
#define CONNECT_NOTIFY_CB_OFFSET 32u
#define CONNECT_NOTIFY_CTX_OFFSET 36u
#define OPEN_SOFTBUTTON_CB_OFFSET 8u
#define OPEN_SOFTBUTTON_CTX_OFFSET 12u
#define OPEN_DEVICE_OFFSET 16u
#endif

static uintptr_t context_pointer(const void* context, unsigned long offset)
{
    uintptr_t value = 0;
    if (context != NULL)
        memcpy(&value, (const unsigned char*)context + offset, sizeof(value));
    return value;
}

static int context_int(const void* context, unsigned long offset)
{
    int value = 0;
    if (context != NULL)
        memcpy(&value, (const unsigned char*)context + offset, sizeof(value));
    return value;
}

static void set_context_int(void* context, unsigned long offset, int value)
{
    if (context != NULL)
        memcpy((unsigned char*)context + offset, &value, sizeof(value));
}

/* Optional call trace for diagnosing which vtable slots an original applet uses. */
static void trace_slot(const char* label, int value)
{
    const char* path = getenv("G19_LGS_BRIDGE_TRACE");
    FILE* file;
    if (path == NULL)
        return;
    file = fopen(path, "a");
    if (file == NULL)
        return;
    fprintf(file, "%s %d\n", label, value);
    fclose(file);
}

/* Same trace channel, but for the applet identity carried in lgLcdConnectContext. */
static void trace_name(const char* label, const char* name)
{
    const char* path = getenv("G19_LGS_BRIDGE_TRACE");
    FILE* file;
    if (path == NULL || name == NULL)
        return;
    file = fopen(path, "a");
    if (file == NULL)
        return;
    fprintf(file, "%s %s\n", label, name);
    fclose(file);
}

/* The first context field is appFriendlyName. LGS uses it to distinguish, for example,
 * "Logitech Leistungsanzeige" from "Logitech LCD-Uhr" inside the same LCDClock.exe process. */
static uint32_t copy_friendly_name(const void* context, char* output, size_t capacity)
{
    const wchar_t* source;
    int written;
    MEMORY_BASIC_INFORMATION info;

    output[0] = '\0';
    if (context == NULL || capacity < 2)
        return 0;

    source = (const wchar_t*)context_pointer(context, 0);
    if (source == NULL)
        return 0;
    if (VirtualQuery((LPCVOID)source, &info, sizeof(info)) == 0
        || (info.State != MEM_COMMIT)
        || (info.Protect & PAGE_NOACCESS)
        || (info.Protect & PAGE_GUARD))
        return 0;

    written = WideCharToMultiByte(CP_UTF8, 0, source, -1, output, (int)capacity, NULL, NULL);
    if (written <= 1)
    {
        output[0] = '\0';
        return 0;
    }

    /* The wire payload carries text bytes only, never the terminating NUL. */
    return (uint32_t)(written - 1);
}

/* The server creates one pipe instance per connection. Parallel applets can hit the short window
 * before the next instance exists, so wait for a free one instead of failing their startup. */
static HANDLE open_pipe_with_retry(void)
{
    ULONGLONG deadline = GetTickCount64() + 2000;
    const wchar_t* name = pipe_name();
    for (;;)
    {
        DWORD error;
        HANDLE pipe = CreateFileW(name, GENERIC_READ | GENERIC_WRITE, 0, NULL,
            OPEN_EXISTING, 0, NULL);
        if (pipe != INVALID_HANDLE_VALUE)
            return pipe;

        error = GetLastError();
        if (error != ERROR_PIPE_BUSY)
        {
            trace_slot("PipeOpenErr", (int)error);
            return INVALID_HANDLE_VALUE;
        }
        if (GetTickCount64() >= deadline)
        {
            trace_slot("PipeBusyTimeout", (int)error);
            return INVALID_HANDLE_VALUE;
        }
        WaitNamedPipeW(name, 200);
    }
}

/* One request/response round trip. A missing host is an explicit error, never a fake success. */
static uint32_t send_request(uint32_t code, const void* payload, uint32_t length, uint32_t* value)
{
    /* Only the fixed header lives on the stack. Large frames are written straight from the
     * caller's buffer: keeping 300 KB here as well as in slot_update_bitmap overflowed the
     * relatively small stack of an applet's render thread. */
    unsigned char request[IPC_HEADER];
    unsigned char response[IPC_RESPONSE_HEADER];
    unsigned char scratch[512];
    HANDLE pipe;
    DWORD written = 0;
    DWORD read = 0;
    uint32_t result;
    uint32_t text_length;

    if (length > IPC_MAX_PAYLOAD)
        return LGS_ERR_INVALID;

    put_u32(request, IPC_MAGIC);
    put_u32(request + 4, code);
    put_u32(request + 8, length);

    pipe = open_pipe_with_retry();
    if (pipe == INVALID_HANDLE_VALUE)
        return LGS_ERR_NO_SERVICE;

    /* The host reads the fixed header first. Send it separately so a large frame never has to
     * fit into the pipe's input buffer together with the header in a single write. */
    if (!WriteFile(pipe, request, IPC_HEADER, &written, NULL) || written != IPC_HEADER)
    {
        trace_slot("WriteHeaderErr", (int)GetLastError());
        CloseHandle(pipe);
        return LGS_ERR_INVALID;
    }
    if (length > 0 &&
        (!WriteFile(pipe, payload, length, &written, NULL) || written != length))
    {
        trace_slot("WritePayloadErr", (int)GetLastError());
        CloseHandle(pipe);
        return LGS_ERR_INVALID;
    }

    memset(response, 0, sizeof(response));
    if (!ReadFile(pipe, response, IPC_RESPONSE_HEADER, &read, NULL)
        || read < IPC_RESPONSE_HEADER)
    {
        trace_slot("ReadResponseErr", (int)GetLastError());
        CloseHandle(pipe);
        return LGS_ERR_INVALID;
    }
    /* The host answers with the logical request code; keyed requests carry the high flag only
     * on the wire request, so mask it before comparing the response. */
    if (get_u32(response) != IPC_MAGIC
        || get_u32(response + 4) != (code & ~IPC_KEYED_FLAG))
    {
        trace_slot("BadResponse", (int)code);
        CloseHandle(pipe);
        return LGS_ERR_INVALID;
    }

    result = get_u32(response + 12);
    if (value != NULL)
        *value = get_u32(response + 16);

    /* Drain optional diagnostic text so the next response starts at a clean header. */
    text_length = get_u32(response + 8);
    while (text_length > 0)
    {
        DWORD chunk = text_length > sizeof(scratch) ? (DWORD)sizeof(scratch) : text_length;
        if (!ReadFile(pipe, scratch, chunk, &read, NULL) || read == 0)
            break;
        text_length -= read;
    }

    CloseHandle(pipe);
    return result;
}

/* Matches LgsIpcProtocol.ComputeSessionKey in the managed host. */
static uint32_t fnv1a_key(const char* text, uint32_t length)
{
    uint32_t hash = 2166136261u;
    uint32_t i;
    for (i = 0; i < length; ++i)
    {
        hash ^= (unsigned char)text[i];
        hash *= 16777619u;
    }
    return hash == 0 ? 1u : hash;
}

/* Requests after Connect carry the applet session key so one process can host several LGS
 * registrations. The key goes in front of the original payload; the high code bit marks it. */
static uint32_t send_keyed_request(uint32_t code, uint32_t key, const void* payload,
    uint32_t length, uint32_t* value)
{
    uint32_t framedLength = length + 4;
    unsigned char stack[512];
    unsigned char* framed;
    uint32_t result;

    if (key == 0 || framedLength > IPC_MAX_PAYLOAD)
        return send_request(code, payload, length, value);

    framed = framedLength <= sizeof(stack) ? stack : (unsigned char*)malloc(framedLength);
    if (framed == NULL)
        return LGS_ERR_INVALID;

    put_u32(framed, key);
    if (length > 0)
        memcpy(framed + 4, payload, length);
    result = send_request(IPC_KEYED_FLAG | code, framed, framedLength, value);
    if (framed != stack)
        free(framed);
    return result;
}

/* The applet gives us no friendly name, so use the executable that loaded this DLL. */
static uint32_t init_from_host(void)
{
    wchar_t path[MAX_PATH + 1];
    trace_slot("Init", 0);
    char name[256];
    DWORD length = GetModuleFileNameW(NULL, path, MAX_PATH);
    wchar_t* file;
    int utf8;

    if (length == 0 || length >= MAX_PATH)
        return send_request(REQ_INIT, NULL, 0, NULL);

    path[length] = L'\0';
    file = wcsrchr(path, L'\\');
    file = file == NULL ? path : file + 1;
    utf8 = WideCharToMultiByte(CP_UTF8, 0, file, -1, name, sizeof(name), NULL, NULL);
    if (utf8 <= 1)
        return send_request(REQ_INIT, NULL, 0, NULL);

    /* WideCharToMultiByte includes the terminating NUL; the protocol carries text bytes only. */
    return send_request(REQ_INIT, name, (uint32_t)(utf8 - 1), NULL);
}

/* ---- GetInterface(1..5) function table ------------------------------------------------- */

static uint32_t __stdcall slot_init(void)
{
    /* The original LgLcdApi.Init returns a Win32 error code: 0 = success. Applets that check
     * "Init() == ERROR_SUCCESS" exit immediately if we report 1 here. */
    return init_from_host();
}
static uint32_t __stdcall slot_shutdown(void) { trace_slot("Shutdown", 1); return send_request(REQ_DEINIT, NULL, 0, NULL); }
static uint32_t __stdcall slot_connect_one(uint32_t ignored) { (void)ignored; trace_slot("Connect1", 2); return send_request(REQ_CONNECT, NULL, 0, NULL); }
/* Slots 3/5 are the context-taking lgLcdConnect variants (ret $4), not a bare name pointer.
 * Read appFriendlyName from context+0 so the host can identify the exact LGS applet. */
static uint32_t __stdcall slot_connect_friendly(void* context)
{
    char name[256];
    uint32_t length;
    uint32_t key = 0;
    uint32_t result;
    trace_slot("ConnectFriendly", 3);
    length = copy_friendly_name(context, name, sizeof(name));
    if (length > 0)
        trace_name("ConnectName", name);
    result = send_request(REQ_CONNECT, length > 0 ? name : NULL, length, &key);
    if (result == LGS_OK && key == 0 && length > 0)
        key = fnv1a_key(name, length);
    if (result == LGS_OK && context != NULL)
        set_context_int(context, CONNECT_CONNECTION_OFFSET, (int)key);
    return result;
}

/* Notification callback registered by ConnectContextEx.OnNotify (context+0x20/+0x24). */
typedef int (__stdcall *notify_fn)(int connection, void* context, int code,
    int param1, int param2, int param3, int param4);

typedef struct notify_job {
    notify_fn callback;
    void* context;
    int connection;
} notify_job;

/* ConnectContextEx.OnConfigure (context+0x0C/+0x10) is a separate callback: LCDMon draws the
 * "Konfigurieren/Abbrechen" overlay and invokes it only after the user confirms. Keep one entry per
 * connection because one process can register several applets (LCDClock.exe). */
typedef int (__stdcall *configure_fn)(int connection, void* context);

#define MAX_CONFIGURE_SLOTS 16

typedef struct configure_slot {
    int connection;
    configure_fn callback;
    void* context;
} configure_slot;

static configure_slot configure_slots[MAX_CONFIGURE_SLOTS];
static SRWLOCK configure_lock = SRWLOCK_INIT;

static void store_configure(int connection, configure_fn callback, void* context)
{
    int i;
    AcquireSRWLockExclusive(&configure_lock);
    for (i = 0; i < MAX_CONFIGURE_SLOTS; ++i)
    {
        if (configure_slots[i].callback == NULL || configure_slots[i].connection == connection)
        {
            configure_slots[i].connection = connection;
            configure_slots[i].callback = callback;
            configure_slots[i].context = context;
            break;
        }
    }
    ReleaseSRWLockExclusive(&configure_lock);
    if (i == MAX_CONFIGURE_SLOTS)
        trace_slot("ConfigureSlotsFull", 0);
}

typedef struct configure_job {
    configure_fn callback;
    void* context;
    int connection;
} configure_job;

static DWORD WINAPI configure_thread(LPVOID parameter)
{
    configure_job* job = (configure_job*)parameter;
    trace_slot("OnConfigure", job->connection);
    job->callback(job->connection, job->context);
    free(job);
    return 0;
}

/* Runs off the render thread: the applet opens its own host window in this callback. */
static void invoke_configure(uint32_t connection)
{
    configure_fn callback = NULL;
    void* context = NULL;
    int i;

    AcquireSRWLockShared(&configure_lock);
    for (i = 0; i < MAX_CONFIGURE_SLOTS; ++i)
    {
        if (configure_slots[i].callback != NULL
            && configure_slots[i].connection == (int)connection)
        {
            callback = configure_slots[i].callback;
            context = configure_slots[i].context;
            break;
        }
    }
    ReleaseSRWLockShared(&configure_lock);

    if (callback == NULL)
    {
        trace_slot("ConfigureCallbackMissing", (int)connection);
        return;
    }

    configure_job* job = (configure_job*)malloc(sizeof(*job));
    if (job == NULL)
        return;
    job->callback = callback;
    job->context = context;
    job->connection = (int)connection;
    HANDLE thread = CreateThread(NULL, 0, configure_thread, job, 0, NULL);
    if (thread != NULL)
        CloseHandle(thread);
    else
        free(job);
}

/* lgLcdOpenContext.OnSoftbuttonsChanged (context+0x08/+0x0C) is how original applets receive LCD
 * key edges; most of them never poll ReadSoftButtons. Keep one callback per opened device so a
 * process with several registrations never gets another applet's keys. */
typedef int (__stdcall *softbutton_fn)(int device, uint32_t buttons, void* context);

#define MAX_SOFTBUTTON_SLOTS 16

typedef struct softbutton_slot {
    int device;
    softbutton_fn callback;
    void* context;
} softbutton_slot;

static softbutton_slot softbutton_slots[MAX_SOFTBUTTON_SLOTS];
static SRWLOCK softbutton_lock = SRWLOCK_INIT;

static void store_softbutton(int device, softbutton_fn callback, void* context)
{
    int i;
    AcquireSRWLockExclusive(&softbutton_lock);
    for (i = 0; i < MAX_SOFTBUTTON_SLOTS; ++i)
    {
        if (softbutton_slots[i].callback == NULL || softbutton_slots[i].device == device)
        {
            softbutton_slots[i].device = device;
            softbutton_slots[i].callback = callback;
            softbutton_slots[i].context = context;
            break;
        }
    }
    ReleaseSRWLockExclusive(&softbutton_lock);
    if (i == MAX_SOFTBUTTON_SLOTS)
        trace_slot("SoftbuttonSlotsFull", 0);
    else
        trace_slot("SoftbuttonRegistered", device);
}

typedef struct softbutton_job {
    softbutton_fn callback;
    void* context;
    int device;
    uint32_t buttons;
} softbutton_job;

/* Runs off the render thread: an applet may render synchronously from its own callback. */
static DWORD WINAPI softbutton_thread(LPVOID parameter)
{
    softbutton_job* job = (softbutton_job*)parameter;
    trace_slot("SoftbuttonCallback", (int)job->buttons);
    job->callback(job->device, job->buttons, job->context);
    free(job);
    return 0;
}

static void invoke_softbuttons(int device, uint32_t buttons)
{
    softbutton_fn callback = NULL;
    void* context = NULL;
    int i;

    AcquireSRWLockShared(&softbutton_lock);
    for (i = 0; i < MAX_SOFTBUTTON_SLOTS; ++i)
    {
        if (softbutton_slots[i].callback != NULL && softbutton_slots[i].device == device)
        {
            callback = softbutton_slots[i].callback;
            context = softbutton_slots[i].context;
            break;
        }
    }
    ReleaseSRWLockShared(&softbutton_lock);

    if (callback == NULL)
    {
        trace_slot("SoftbuttonCallbackMissing", device);
        return;
    }

    softbutton_job* job = (softbutton_job*)malloc(sizeof(*job));
    if (job == NULL)
        return;
    job->callback = callback;
    job->context = context;
    job->device = device;
    job->buttons = buttons;
    HANDLE thread = CreateThread(NULL, 0, softbutton_thread, job, 0, NULL);
    if (thread != NULL)
        CloseHandle(thread);
    else
        free(job);
}

/* LCore pushes DeviceArrival into applets after ConnectEx. Without it they wait forever.
 * Deliver it on a separate thread so ConnectEx can return before the callback runs. */
static DWORD WINAPI notify_thread(LPVOID parameter)
{
    notify_job* job = (notify_job*)parameter;
    Sleep(80);
    trace_slot("NotifyDeviceArrival", 1);
    job->callback(job->connection, job->context, 1, 2, 0, 0, 0);

    /* Logitech LCD SDK: 4 = APPLET_DISABLED, 5 = APPLET_ENABLED. Sending 4 makes original
     * applets shut their render loop down even though the display is healthy. */
    trace_slot("NotifyAppletEnabled", 5);
    job->callback(job->connection, job->context, 5, 2, 0, 0, 0);
    free(job);
    return 0;
}

/* Slot 4 is lgLcdConnectEx. On x86 the original DLL reads context+0x20/+0x24 as the notification
 * callback and writes the connection handle at context+0x14; the offsets below are the same fields
 * widened to pointer size on x64. */
static uint32_t __stdcall slot_connect_ex(void* context)
{
    char name[256];
    uint32_t name_length;
    uint32_t connection = 0;
    uint32_t result;
    trace_slot("ConnectEx", 4);
    name_length = copy_friendly_name(context, name, sizeof(name));
    if (name_length > 0)
        trace_name("ConnectName", name);
    result = send_request(REQ_CONNECT, name_length > 0 ? name : NULL, name_length, &connection);
    if (result != LGS_OK)
        return result;
    if (connection == 0 && name_length > 0)
        connection = fnv1a_key(name, name_length);

    if (context != NULL) {
        configure_fn configure = (configure_fn)context_pointer(context, CONNECT_CONFIGURE_CB_OFFSET);
        notify_fn callback = (notify_fn)context_pointer(context, CONNECT_NOTIFY_CB_OFFSET);
        /* The session key doubles as the connection handle inside this local bridge. */
        set_context_int(context, CONNECT_CONNECTION_OFFSET, (int)connection);
        if (configure != NULL) {
            trace_slot("ConfigureRegistered", 1);
            store_configure((int)connection, configure,
                (void*)context_pointer(context, CONNECT_CONFIGURE_CTX_OFFSET));
            /* Tell the host this registration can handle its settings overlay. */
            send_keyed_request(REQ_CONFIGURE_AVAILABLE, connection, NULL, 0, NULL);
        }
        if (callback != NULL) {
            notify_job* job = (notify_job*)malloc(sizeof(*job));
            if (job != NULL) {
                job->callback = callback;
                job->context = (void*)context_pointer(context, CONNECT_NOTIFY_CTX_OFFSET);
                job->connection = (int)connection;
                HANDLE thread = CreateThread(NULL, 0, notify_thread, job, 0, NULL);
                if (thread != NULL)
                    CloseHandle(thread);
                else {
                    trace_slot("NotifyThreadError", 0);
                    free(job);
                }
            }
        }
    }
    return result;
}

/* Stack cleanup must match the original vtable exactly: slot 6 = ret $0xc. */
static uint32_t __stdcall slot_disconnect(uint32_t connection, uint32_t reserved1, uint32_t reserved2)
{
    (void)reserved1; (void)reserved2;
    trace_slot("Disconnect", 6);
    return send_keyed_request(REQ_DISCONNECT, connection, NULL, 0, NULL);
}

static uint32_t __stdcall slot_close(uint32_t device)
{
    trace_slot("Close", 11);
    return send_keyed_request(REQ_CLOSE, device, NULL, 0, NULL);
}

static uint32_t __stdcall slot_read_buttons(uint32_t device, uint32_t* buttons)
{
    trace_slot("ReadButtons", 12);
    uint32_t value = 0;
    uint32_t result;
    if (buttons == NULL)
        return LGS_ERR_INVALID;
    result = send_keyed_request(REQ_READ_BUTTONS, device, NULL, 0, &value);
    *buttons = value;
    return result;
}

static uint32_t __stdcall slot_update_bitmap(uint32_t device, const uint32_t* bitmap, uint32_t priority)
{
    trace_slot("UpdateBitmap", 13);
    trace_slot("BitmapDevice", (int)device);
    /* Original lgLcdUpdateBitmap is __stdcall with three arguments (ret $0xc). Clean up only
     * eight bytes here and every rendered frame leaks four bytes until the applet crashes.
     * The keyed wire form prepends the applet session key: key + format + byte length + priority
     * + pixels. Dropping either the key or the priority makes registrations from one process
     * overwrite each other instead of compositing. */
    unsigned char* payload;
    const unsigned char* pixels;
    uint32_t format;
    uint32_t size;
    uint32_t result;
    uint32_t signal = 0;

    if (bitmap == NULL)
        return LGS_ERR_INVALID;

    format = bitmap[0];
    if (format != 3)
    {
        /* The shim only implements the colour framebuffer used by the G19. No silent conversion. */
        return LGS_ERR_INVALID;
    }

    size = 320 * 240 * 4;
    pixels = (const unsigned char*)(bitmap + 1);

    payload = (unsigned char*)malloc(16 + (size_t)size);
    if (payload == NULL)
    {
        trace_slot("BitmapAllocErr", (int)(16 + size));
        return LGS_ERR_INVALID;
    }
    put_u32(payload, device);
    put_u32(payload + 4, format);
    put_u32(payload + 8, size);
    put_u32(payload + 12, priority);
    memcpy(payload + 16, pixels, size);
    result = send_request(IPC_KEYED_FLAG | REQ_UPDATE_BITMAP, payload, 16 + size, &signal);
    free(payload);
    if (result == LGS_OK)
    {
        if ((signal & IPC_BUTTON_MASK_FLAG) != 0)
            invoke_softbuttons((int)device, signal & IPC_BUTTON_MASK_VALUE);
        if ((signal & IPC_CONFIGURE_REQUESTED_FLAG) != 0)
            invoke_configure(device);
    }
    return result;
}

/* Slot 26 is lgLcdOpen: the device handle is context+0x10 on x86 and context+0x18 on x64. */
static uint32_t __stdcall slot_open(void* context)
{
    /* OpenContext[0] is the connection handle written by ConnectEx; in this bridge that handle is
     * the session key. Reuse it as the device handle so later calls can route to the same applet. */
    uint32_t key = (uint32_t)context_int(context, 0);
    uint32_t device = 0;
    uint32_t result;
    trace_slot("Open", 26);
    result = send_keyed_request(REQ_OPEN, key, NULL, 0, &device);
    if (result == LGS_OK && context != NULL)
    {
        uint32_t handle = key != 0 ? key : (device != 0 ? device : 1u);
        softbutton_fn softbuttons =
            (softbutton_fn)context_pointer(context, OPEN_SOFTBUTTON_CB_OFFSET);
        set_context_int(context, OPEN_DEVICE_OFFSET, (int)handle);
        if (softbuttons != NULL)
            store_softbutton((int)handle, softbuttons,
                (void*)context_pointer(context, OPEN_SOFTBUTTON_CTX_OFFSET));
    }
    return result;
}

/* Traced placeholders: each slot logs its own index so the applet's real call sequence is visible. */
#define DEFINE_OK_SLOT(name, index, sig, unused) \
    static uint32_t __stdcall name sig { unused trace_slot("Ok", index); return LGS_OK; }

DEFINE_OK_SLOT(slot_ok_07,  7,  (uint32_t a, uint32_t b, uint32_t c),  (void)a; (void)b; (void)c;)
DEFINE_OK_SLOT(slot_ok_08,  8,  (uint32_t a, uint32_t b, uint32_t c),  (void)a; (void)b; (void)c;)
DEFINE_OK_SLOT(slot_ok_09,  9,  (uint32_t a, uint32_t b, uint32_t c),  (void)a; (void)b; (void)c;)
DEFINE_OK_SLOT(slot_ok_14, 14,  (uint32_t a),                          (void)a;)
DEFINE_OK_SLOT(slot_ok_15, 15,  (uint32_t a),                          (void)a;)
DEFINE_OK_SLOT(slot_ok_16, 16,  (uint32_t a),                          (void)a;)
DEFINE_OK_SLOT(slot_ok_17, 17,  (uint32_t a),                          (void)a;)
DEFINE_OK_SLOT(slot_ok_18, 18,  (uint32_t a),                          (void)a;)
DEFINE_OK_SLOT(slot_ok_19, 19,  (uint32_t a, uint32_t b),              (void)a; (void)b;)
DEFINE_OK_SLOT(slot_ok_20, 20,  (uint32_t a, uint32_t b),              (void)a; (void)b;)
DEFINE_OK_SLOT(slot_ok_21, 21,  (uint32_t a),                          (void)a;)
DEFINE_OK_SLOT(slot_ok_22, 22,  (uint32_t a),                          (void)a;)
DEFINE_OK_SLOT(slot_ok_23, 23,  (uint32_t a),                          (void)a;)
DEFINE_OK_SLOT(slot_ok_25, 25,  (uint32_t a),                          (void)a;)
DEFINE_OK_SLOT(slot_ok_27, 27,  (uint32_t a),                          (void)a;)

/* Slot 24 is SetAsLCDForegroundApp; it must reach the shim, not return a silent success. */
static uint32_t __stdcall slot_set_foreground(uint32_t device, uint32_t foreground)
{
    trace_slot("SetForeground", 24);
    unsigned char payload[8];
    put_u32(payload, device);
    put_u32(payload + 4, foreground);
    return send_keyed_request(REQ_SET_FOREGROUND, device, payload, sizeof(payload), NULL);
}

typedef uint32_t(__stdcall *lgs_slot)();

static lgs_slot interface_table[28] = {
    slot_init,            /* 0x00 Init */
    slot_shutdown,        /* 0x04 Shutdown */
    slot_connect_one,     /* 0x08 Connect */
    slot_connect_friendly,/* 0x0C Connect by friendly name */
    slot_connect_ex,      /* 0x10 ConnectEx (context+0x20 holds the notification callback) */
    slot_connect_friendly,/* 0x14 Connect by friendly name */
    slot_disconnect,      /* 0x18 Disconnect */
    slot_ok_07,           /* 0x1C Enumerate */
    slot_ok_08,           /* 0x20 EnumerateEx */
    slot_ok_09,           /* 0x24 SetDeviceFamilies */
    slot_connect_one,     /* 0x28 Connect wrapper */
    slot_close,           /* 0x2C Close */
    slot_read_buttons,    /* 0x30 ReadSoftButtons */
    slot_update_bitmap,   /* 0x34 UpdateBitmap */
    slot_ok_14,           /* 0x38 SetAsLCDForegroundApp */
    slot_ok_15,           /* 0x3C foreground wrapper */
    slot_ok_16,           /* 0x40 */
    slot_ok_17,           /* 0x44 */
    slot_ok_18,           /* 0x48 */
    slot_ok_19,           /* 0x4C */
    slot_ok_20,           /* 0x50 */
    slot_ok_21,           /* 0x54 */
    slot_ok_22,           /* 0x58 */
    slot_ok_23,           /* 0x5C */
    slot_set_foreground,  /* 0x60 SetAsLCDForegroundApp */
    slot_ok_25,           /* 0x64 */
    slot_open,            /* 0x68 Open (device handle written at context+0x10) */
    slot_ok_27,           /* 0x6C SwitchToFinder */
};

/* Original LgLcdApi.GetInterface is __stdcall (ret $4); a __cdecl export corrupts the caller's stack.
 * The undecorated export name is provided by lgLcdApi.def. */
void* __stdcall GetInterface(int id)
{
    trace_slot("GetInterface", id);
    if (id < 1 || id > 5)
        return NULL;
    return interface_table;
}

/* The original LgLcdApi exports these self-registration entry points as well. */
HRESULT __stdcall DllRegisterServer(void) { return S_OK; }
HRESULT __stdcall DllUnregisterServer(void) { return S_OK; }

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID reserved)
{
    (void)module;
    (void)reason;
    (void)reserved;
    return TRUE;
}
