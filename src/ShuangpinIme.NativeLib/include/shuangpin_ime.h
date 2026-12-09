#ifndef SHUANGPIN_IME_H
#define SHUANGPIN_IME_H

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

typedef void* spime_handle_t;

/* Input modes */
#define SPIME_MODE_HYBRID    0  /* 双拼 + 全拼同时混合输入 */
#define SPIME_MODE_YINXING   1  /* 小鹤音形（双拼 + 鹤形辅助码） */
#define SPIME_MODE_SHUANGPIN 2  /* 纯双拼 */
#define SPIME_MODE_QUANPIN   3  /* 纯全拼 */

spime_handle_t spime_create(const char* dicts_dir, const char* schemes_dir, const char* user_dict_path);
void           spime_destroy(spime_handle_t handle);

int            spime_set_scheme(spime_handle_t handle, const char* scheme_id);
void           spime_set_input_mode(spime_handle_t handle, int mode);
int            spime_load_dict(spime_handle_t handle, const char* file_path);

void           spime_process_char(spime_handle_t handle, char ascii_char);
int            spime_backspace(spime_handle_t handle);
int            spime_next_page(spime_handle_t handle);
int            spime_prev_page(spime_handle_t handle);
void           spime_clear(spime_handle_t handle);

/* Returns newly allocated UTF-8 string (or NULL). Caller must call spime_free_string(). */
char*          spime_select_candidate(spime_handle_t handle, int index_on_page);
char*          spime_get_state_json(spime_handle_t handle);
void           spime_free_string(char* ptr);

#ifdef __cplusplus
}
#endif

#endif /* SHUANGPIN_IME_H */
