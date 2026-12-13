#include "ghostpad.h"
#include <cstdio>
#include <cstring>
#include <windows.h>

int main(int argc, char** argv) {
    gp_client client = nullptr;
    auto check = [](int32_t code) { if (code) std::fprintf(stderr, "GhostPad error %d: %s\n", code, gp_last_error()); return code == GP_OK; };
    if (!check(gp_open(&client))) return 1;
    gp_controller controllers[4]{}; uint32_t count = 0;
    bool ok = check(gp_list(client, controllers, 4, &count));
    if (ok) {
        std::printf("%u configured controllers\n", count);
        for (uint32_t i = 0; i < count; i++) std::printf("%s: %s\n", controllers[i].name, controllers[i].connected ? "connected" : "disconnected");
    }
    if (ok && argc > 1 && std::strcmp(argv[1], "--smoke") == 0) {
        gp_id id{}; gp_writer writer{};
        if (!check(gp_create(client, "Native SDK probe", 0, &id))) { gp_close(client); return 1; }
        ok = check(gp_connect(client, id));
        if (ok) {
            ok = check(gp_acquire(client, id, &writer));
            if (ok) {
                gp_state state{}; state.buttons = GP_SOUTH;
                ok = check(gp_submit(client, &writer, &state)); Sleep(100);
                if (!check(gp_reset(client, &writer))) ok = false;
                if (!check(gp_release(client, &writer))) ok = false;
            }
        }
        if (!check(gp_disconnect(client, id))) ok = false;
        if (!check(gp_delete(client, id))) ok = false;
    }
    gp_close(client); return ok ? 0 : 1;
}
