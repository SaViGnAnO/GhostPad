#include "ghostpad.h"
#include <windows.h>
#include <vector>
#include <string>
#include <mutex>
#include <cstring>
#include <stdexcept>
#include <cmath>
#include <limits>

struct gp_client_impl { HANDLE pipe = INVALID_HANDLE_VALUE; std::mutex gate; bool broken = false; };
namespace {
thread_local std::string error;
struct buffer {
    std::vector<uint8_t> data;
    size_t position = 0;
    template<class T> void put(const T& value) {
        const auto* first = reinterpret_cast<const uint8_t*>(&value);
        data.insert(data.end(), first, first + sizeof(T));
    }
    template<class T> T get() {
        if (position + sizeof(T) > data.size()) throw std::runtime_error("Truncated broker response.");
        T value{}; std::memcpy(&value, data.data() + position, sizeof(T)); position += sizeof(T); return value;
    }
    void text(const char* value) {
        const size_t length = std::strlen(value);
        if (length > 4096) throw std::runtime_error("Text exceeds protocol limit.");
        put(static_cast<int32_t>(length));
        data.insert(data.end(), value, value + length);
    }
    std::string text() {
        const int32_t length = get<int32_t>();
        if (length < 0 || length > 4096 || position + length > data.size()) throw std::runtime_error("Invalid broker text.");
        std::string value(reinterpret_cast<const char*>(data.data() + position), static_cast<size_t>(length));
        position += length; return value;
    }
};
struct response { int32_t code; std::string message; gp_id lease{}, generation{}; std::vector<gp_controller> controllers; std::vector<gp_output> output; };
int32_t fail(int32_t code, const char* message) { error = message; return code; }
void transfer(HANDLE pipe, uint8_t* data, DWORD length, bool write) {
    while (length != 0) {
        OVERLAPPED operation{}; operation.hEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
        if (!operation.hEvent) throw std::runtime_error("Cannot create I/O event.");
        DWORD completed = 0;
        BOOL ok = write ? WriteFile(pipe, data, length, &completed, &operation) : ReadFile(pipe, data, length, &completed, &operation);
        DWORD ioError = ok ? ERROR_SUCCESS : GetLastError();
        if (!ok && ioError == ERROR_IO_PENDING) {
            if (WaitForSingleObject(operation.hEvent, 120000) != WAIT_OBJECT_0) {
                CancelIoEx(pipe, &operation);
                GetOverlappedResult(pipe, &operation, &completed, TRUE);
                CloseHandle(operation.hEvent);
                throw std::runtime_error("Broker I/O timed out.");
            }
            ok = GetOverlappedResult(pipe, &operation, &completed, FALSE);
            if (!ok) ioError = GetLastError();
        }
        CloseHandle(operation.hEvent);
        if (!ok || completed == 0) throw std::runtime_error("Broker I/O failed: " + std::to_string(ioError));
        data += completed; length -= completed;
    }
}
response call(gp_client client, uint8_t op, gp_id id = {}, const gp_writer* writer = nullptr,
              const gp_state* state = nullptr, const char* name = "", bool autoConnect = false,
              const gp_chatpad_state* chatpad = nullptr) {
    if (!client) throw std::runtime_error("Client is null.");
    std::lock_guard guard(client->gate);
    if (client->broken) throw std::runtime_error("Connection failed; open a new client.");
    buffer request;
    request.put<uint16_t>(1); request.put(op); request.put(id);
    request.put(writer ? writer->token : gp_id{}); request.put(writer ? writer->generation : gp_id{});
    request.put(writer ? writer->sequence : uint64_t{});
    const gp_state neutral{}; if (!state) state = &neutral;
    request.put(state->buttons); request.put(state->dpad);
    request.put(state->left_x); request.put(state->left_y); request.put(state->right_x); request.put(state->right_y);
    request.put(state->left_trigger); request.put(state->right_trigger);
    request.text(name); request.put<uint8_t>(autoConnect ? 1 : 0);
    if (op == 14) {
        request.put(chatpad->modifiers);
        for (auto key : chatpad->keys) request.put(key);
    }
    try {
        auto size = static_cast<int32_t>(request.data.size());
        transfer(client->pipe, reinterpret_cast<uint8_t*>(&size), sizeof(size), true);
        transfer(client->pipe, request.data.data(), static_cast<DWORD>(request.data.size()), true);
        transfer(client->pipe, reinterpret_cast<uint8_t*>(&size), sizeof(size), false);
        if (size <= 0 || size > 65536) throw std::runtime_error("Invalid response frame size.");
        buffer reply; reply.data.resize(size); transfer(client->pipe, reply.data.data(), size, false);
        if (reply.get<uint16_t>() != 1) throw std::runtime_error("Incompatible protocol.");
        response result; result.code = reply.get<int32_t>(); result.message = reply.text();
        if (result.code < 0 || result.code > 9) throw std::runtime_error("Invalid response status.");
        result.lease = reply.get<gp_id>(); result.generation = reply.get<gp_id>();
        auto count = reply.get<int32_t>();
        if (count < 0 || count > 4) throw std::runtime_error("Invalid controller count.");
        for (int32_t i = 0; i < count; i++) {
            gp_controller c{}; c.id = reply.get<gp_id>(); auto text = reply.text();
            if (text.size() >= sizeof(c.name)) throw std::runtime_error("Controller name exceeds ABI buffer.");
            std::memcpy(c.name, text.c_str(), text.size() + 1);
            c.auto_connect = reply.get<uint8_t>(); c.connected = reply.get<uint8_t>(); c.generation = reply.get<gp_id>();
            c.has_writer = reply.get<uint8_t>(); reply.text(); result.controllers.push_back(c);
        }
        count = reply.get<int32_t>();
        if (count < 0 || count > 64) throw std::runtime_error("Invalid output count.");
        for (int32_t i = 0; i < count; i++) {
            gp_output output{}; output.sequence = reply.get<uint32_t>();
            output.source = reply.get<uint8_t>(); output.report_id = reply.get<uint8_t>();
            const auto length = reply.get<int32_t>();
            if (length < 0 || length > 256) throw std::runtime_error("Invalid output size.");
            output.length = static_cast<uint32_t>(length);
            for (int32_t n = 0; n < length; n++) output.data[n] = reply.get<uint8_t>();
            result.output.push_back(output);
        }
        if (reply.position != reply.data.size()) throw std::runtime_error("Trailing response data.");
        error = result.message; return result;
    } catch (...) {
        client->broken = true; throw;
    }
}
template<class F> int32_t protect(F action) {
    try { error.clear(); return action(); }
    catch (const std::exception& ex) { return fail(GP_TRANSPORT_ERROR, ex.what()); }
    catch (...) { return fail(GP_TRANSPORT_ERROR, "Unexpected native SDK failure."); }
}
}
extern "C" {
const char* gp_last_error(void) { return error.c_str(); }
int32_t gp_open(gp_client* client) {
    if (!client) return fail(GP_INVALID_ARGUMENT, "Client output is null.");
    *client = nullptr;
    return protect([&]() -> int32_t {
        HANDLE pipe = CreateFileW(L"\\\\.\\pipe\\GhostPad.v1", GENERIC_READ | GENERIC_WRITE, 0, nullptr, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, nullptr);
        if (pipe == INVALID_HANDLE_VALUE) return fail(GP_TRANSPORT_ERROR, "Cannot open GhostPad broker pipe.");
        try { *client = new gp_client_impl; (*client)->pipe = pipe; }
        catch (...) { CloseHandle(pipe); throw; }
        return GP_OK;
    });
}
void gp_close(gp_client client) { if (client) { CloseHandle(client->pipe); delete client; } }
int32_t gp_list(gp_client client, gp_controller* controllers, uint32_t capacity, uint32_t* count) {
    if (!count || (capacity && !controllers)) return fail(GP_INVALID_ARGUMENT, "Invalid list buffers.");
    return protect([&]() -> int32_t {
        auto r = call(client, 1); if (r.code) return r.code;
        *count = static_cast<uint32_t>(r.controllers.size());
        if (capacity < *count) return fail(GP_CAPACITY, "Controller buffer is too small.");
        for (uint32_t i = 0; i < *count; i++) controllers[i] = r.controllers[i];
        return GP_OK;
    });
}
int32_t gp_create(gp_client client, const char* name, int32_t autoConnect, gp_id* controller) {
    if (!name || !controller) return fail(GP_INVALID_ARGUMENT, "Name or controller output is null.");
    return protect([&]() -> int32_t {
        auto r = call(client, 2, {}, nullptr, nullptr, name, autoConnect != 0);
        if (r.code) return r.code;
        if (r.controllers.size() != 1) throw std::runtime_error("Create returned no controller.");
        *controller = r.controllers[0].id; return GP_OK;
    });
}
int32_t gp_configure(gp_client client, gp_id controller, const char* name, int32_t autoConnect) {
    if (!name) return fail(GP_INVALID_ARGUMENT, "Name is null.");
    return protect([&]() { return call(client, 11, controller, nullptr, nullptr, name, autoConnect != 0).code; });
}
int32_t gp_chatpad_enabled(gp_client client, gp_id controller, int32_t* enabled) {
    if (!enabled) return fail(GP_INVALID_ARGUMENT, "Chat pad status output is null.");
    return protect([&]() -> int32_t {
        auto r = call(client, 12, controller);
        if (r.code) return r.code;
        if (r.message == "enabled") *enabled = 1;
        else if (r.message == "disabled") *enabled = 0;
        else throw std::runtime_error("Invalid chat pad status.");
        return GP_OK;
    });
}
int32_t gp_configure_chatpad(gp_client client, gp_id controller, int32_t enabled) {
    return protect([&]() { return call(client, 13, controller, nullptr, nullptr, "", enabled != 0).code; });
}
int32_t gp_connect(gp_client client, gp_id controller) { return protect([&]() { return call(client, 4, controller).code; }); }
int32_t gp_disconnect(gp_client client, gp_id controller) { return protect([&]() { return call(client, 5, controller).code; }); }
int32_t gp_delete(gp_client client, gp_id controller) { return protect([&]() { return call(client, 3, controller).code; }); }
int32_t gp_acquire(gp_client client, gp_id controller, gp_writer* writer) {
    if (!writer) return fail(GP_INVALID_ARGUMENT, "Writer output is null.");
    return protect([&]() -> int32_t {
        auto r = call(client, 6, controller); if (r.code) return r.code;
        *writer = {controller, r.lease, r.generation, 0}; return GP_OK;
    });
}
int32_t gp_submit(gp_client client, gp_writer* writer, const gp_state* state) {
    if (!writer || !state) return fail(GP_INVALID_ARGUMENT, "Writer or state is null.");
    if ((state->buttons & ~1023u) || state->dpad > 8) return fail(GP_INVALID_ARGUMENT, "Unsupported buttons or D-pad.");
    for (auto v : {state->left_x, state->left_y, state->right_x, state->right_y})
        if (!std::isfinite(v) || v < -1 || v > 1) return fail(GP_INVALID_ARGUMENT, "Invalid stick value.");
    for (auto v : {state->left_trigger, state->right_trigger})
        if (!std::isfinite(v) || v < 0 || v > 1) return fail(GP_INVALID_ARGUMENT, "Invalid trigger value.");
    return protect([&]() -> int32_t {
        if (writer->sequence == std::numeric_limits<uint64_t>::max()) return fail(GP_STALE_SEQUENCE, "Sequence exhausted.");
        ++writer->sequence; return call(client, 8, writer->controller, writer, state).code;
    });
}
int32_t gp_submit_chatpad(gp_client client, gp_writer* writer, const gp_chatpad_state* state) {
    if (!writer || !state) return fail(GP_INVALID_ARGUMENT, "Writer or chat pad state is null.");
    for (size_t i = 0; i < 6; ++i) {
        const auto key = state->keys[i];
        if (key && (key < 4 || key > 0xdd)) return fail(GP_INVALID_ARGUMENT, "Invalid HID keyboard usage.");
        for (size_t j = 0; j < i; ++j)
            if (key && key == state->keys[j]) return fail(GP_INVALID_ARGUMENT, "Duplicate HID keyboard usage.");
    }
    return protect([&]() -> int32_t {
        if (writer->sequence == std::numeric_limits<uint64_t>::max()) return fail(GP_STALE_SEQUENCE, "Sequence exhausted.");
        ++writer->sequence; return call(client, 14, writer->controller, writer, nullptr, "", false, state).code;
    });
}
int32_t gp_release(gp_client client, gp_writer* writer) {
    if (!writer) return fail(GP_INVALID_ARGUMENT, "Writer is null.");
    return protect([&]() { return call(client, 7, writer->controller, writer).code; });
}
int32_t gp_reset(gp_client client, gp_writer* writer) {
    const gp_state neutral{}; return gp_submit(client, writer, &neutral);
}
int32_t gp_heartbeat(gp_client client, const gp_writer* writer, gp_output* output, uint32_t capacity, uint32_t* count) {
    if (!writer || !count || (capacity && !output)) return fail(GP_INVALID_ARGUMENT, "Invalid heartbeat arguments.");
    return protect([&]() -> int32_t {
        auto r = call(client, 10, writer->controller, writer); if (r.code) return r.code;
        *count = static_cast<uint32_t>(r.output.size());
        if (capacity < *count) return fail(GP_CAPACITY, "Output buffer too small; reports were consumed.");
        for (uint32_t i = 0; i < *count; i++) output[i] = r.output[i];
        return GP_OK;
    });
}
}
