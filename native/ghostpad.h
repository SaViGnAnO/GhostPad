#pragma once
#include <stdint.h>

#ifdef GHOSTPAD_EXPORTS
#define GP_API __declspec(dllexport)
#else
#define GP_API __declspec(dllimport)
#endif

#ifdef __cplusplus
extern "C" {
#endif

typedef struct gp_client_impl* gp_client;
typedef struct { uint8_t bytes[16]; } gp_id;
typedef struct { gp_id controller, token, generation; uint64_t sequence; } gp_writer;
typedef struct {
    uint32_t buttons;
    uint8_t dpad;
    float left_x, left_y, right_x, right_y, left_trigger, right_trigger;
} gp_state;
/* HID Keyboard/Keypad usages; zero is an empty slot. Modifiers use HID bits 0-7. */
typedef struct { uint8_t modifiers, keys[6]; } gp_chatpad_state;
typedef struct {
    gp_id id, generation;
    char name[321];
    int32_t auto_connect, connected, has_writer;
} gp_controller;
typedef struct {
    uint32_t sequence, length;
    uint8_t source, report_id, data[256];
} gp_output;

enum gp_error {
    GP_OK = 0, GP_INVALID_ARGUMENT = 1, GP_NOT_FOUND = 2, GP_DISCONNECTED = 3,
    GP_WRITER_BUSY = 4, GP_INVALID_LEASE = 5, GP_STALE_SEQUENCE = 6,
    GP_PROVIDER_FAILURE = 7, GP_CAPACITY = 8, GP_PROTOCOL_ERROR = 9,
    GP_TRANSPORT_ERROR = 10
};
enum gp_buttons {
    GP_SOUTH = 1, GP_EAST = 2, GP_WEST = 4, GP_NORTH = 8,
    GP_LEFT_SHOULDER = 16, GP_RIGHT_SHOULDER = 32, GP_VIEW = 64,
    GP_MENU = 128, GP_LEFT_STICK = 256, GP_RIGHT_STICK = 512
};
enum gp_dpad { GP_NEUTRAL, GP_UP, GP_UP_RIGHT, GP_RIGHT, GP_DOWN_RIGHT, GP_DOWN, GP_DOWN_LEFT, GP_LEFT, GP_UP_LEFT };

GP_API int32_t gp_open(gp_client* client);
GP_API void gp_close(gp_client client);
GP_API const char* gp_last_error(void);
GP_API int32_t gp_list(gp_client client, gp_controller* controllers, uint32_t capacity, uint32_t* count);
GP_API int32_t gp_create(gp_client client, const char* name, int32_t auto_connect, gp_id* controller);
GP_API int32_t gp_configure(gp_client client, gp_id controller, const char* name, int32_t auto_connect);
GP_API int32_t gp_chatpad_enabled(gp_client client, gp_id controller, int32_t* enabled);
GP_API int32_t gp_configure_chatpad(gp_client client, gp_id controller, int32_t enabled);
GP_API int32_t gp_connect(gp_client client, gp_id controller);
GP_API int32_t gp_disconnect(gp_client client, gp_id controller);
GP_API int32_t gp_delete(gp_client client, gp_id controller);
GP_API int32_t gp_acquire(gp_client client, gp_id controller, gp_writer* writer);
GP_API int32_t gp_submit(gp_client client, gp_writer* writer, const gp_state* state);
GP_API int32_t gp_submit_chatpad(gp_client client, gp_writer* writer, const gp_chatpad_state* state);
GP_API int32_t gp_release(gp_client client, gp_writer* writer);
GP_API int32_t gp_reset(gp_client client, gp_writer* writer);
/* Call at least every 250 ms while idle. Submit also renews the one-second lease. */
GP_API int32_t gp_heartbeat(gp_client client, const gp_writer* writer, gp_output* output, uint32_t capacity, uint32_t* count);

#ifdef __cplusplus
}
#endif
