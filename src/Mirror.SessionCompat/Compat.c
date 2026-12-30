/* Personal non-DRM mirroring compatibility probe.
 * Calls the separately identified GPL PlayFair dependency.
 * This wrapper is new; dependency source is kept intact under src/Mirror.SessionCompat/vendor.
 */
#include <stdint.h>
#include <string.h>
#include "vendor/playfair/playfair.h"
enum { MODE_COUNT = 4 };
extern const unsigned char fp_reply[MODE_COUNT][142];

static void clear_bytes(volatile unsigned char *data, size_t size)
{
    for (size_t i = 0; i < size; i++) data[i] = 0;
}

__declspec(dllexport) int mirror_fp_reply(unsigned int mode, unsigned char *out, unsigned int size)
{
    if (!out || mode >= MODE_COUNT || size != 142) return -1;
    memcpy(out, fp_reply[mode], 142);
    return 0;
}

__declspec(dllexport) int mirror_fp_derive(const unsigned char *message, unsigned int message_size,
    const unsigned char *wrapped, unsigned int wrapped_size, unsigned char *out, unsigned int out_size)
{
    if (!message || !wrapped || !out || message_size != 164 || wrapped_size != 72 || out_size != 16)
        return -1;
    unsigned char m[164], w[72], k[16];
    memcpy(m, message, sizeof m);
    // C# を経由しない場合も、上流に渡すコピーでヘッダーと配列添字を検証する。
    if (memcmp(m, "FPLY", 4) != 0 || m[4] != 3 || m[12] >= MODE_COUNT)
    {
        clear_bytes(m, sizeof m);
        return -1;
    }
    memcpy(w, wrapped, sizeof w);
    playfair_decrypt(m, w, k);
    memcpy(out, k, sizeof k);
    clear_bytes(m, sizeof m);
    clear_bytes(w, sizeof w);
    clear_bytes(k, sizeof k);
    return 0;
}
