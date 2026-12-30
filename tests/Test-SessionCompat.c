// リポジトリ直下で実行する Linux 用の境界試験。上流処理はスタブに置き換える。
// cc -std=c11 '-D__declspec(x)=' src/Mirror.SessionCompat/Compat.c tests/Test-SessionCompat.c -o /tmp/test-session && /tmp/test-session
#include <assert.h>
#include <stdio.h>
#include <string.h>
#include "../src/Mirror.SessionCompat/vendor/playfair/playfair.h"

const unsigned char fp_reply[4][142] = {0};
static int calls;

void playfair_decrypt(unsigned char *message, unsigned char *wrapped, unsigned char *output)
{
    (void)message;
    (void)wrapped;
    calls++;
    memset(output, 1, 16);
}

int mirror_fp_derive(const unsigned char *, unsigned int, const unsigned char *, unsigned int,
    unsigned char *, unsigned int);

int main(void)
{
    unsigned char message[164] = {'F', 'P', 'L', 'Y', 3};
    unsigned char wrapped[72] = {0};
    unsigned char output[16] = {0};
    const unsigned char untouched[16] = {0};

    for (int mode = 4; mode <= 255; mode++)
    {
        message[12] = (unsigned char)mode;
        assert(mirror_fp_derive(message, 164, wrapped, 72, output, 16) == -1);
    }
    message[12] = 0;
    for (int i = 0; i < 5; i++)
    {
        message[i] ^= 1;
        assert(mirror_fp_derive(message, 164, wrapped, 72, output, 16) == -1);
        message[i] ^= 1;
    }
    assert(mirror_fp_derive(NULL, 164, wrapped, 72, output, 16) == -1);
    assert(mirror_fp_derive(message, 163, wrapped, 72, output, 16) == -1);
    assert(mirror_fp_derive(message, 165, wrapped, 72, output, 16) == -1);
    assert(mirror_fp_derive(message, 164, wrapped, 71, output, 16) == -1);
    assert(mirror_fp_derive(message, 164, wrapped, 72, output, 15) == -1);
    assert(calls == 0 && memcmp(output, untouched, sizeof output) == 0);

    for (int mode = 0; mode < 4; mode++)
    {
        message[12] = (unsigned char)mode;
        assert(mirror_fp_derive(message, 164, wrapped, 72, output, 16) == 0);
        assert(calls == mode + 1);
    }
    puts("PASS: native session input validation");
    return 0;
}
