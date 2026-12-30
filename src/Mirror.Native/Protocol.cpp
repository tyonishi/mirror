// AirPlayの制御メッセージを安全に解析するための独自のRTSP/HTTP境界処理。
// 受信認証・暗号化ストリームの処理とは分離しており、本文は解釈しません。
// Windows SDKのヘッダーを要求しない小さなC ABIとして実装します。
namespace
{
    constexpr int MaxHeader = 16384;
    constexpr int MaxBody = 1024 * 1024;
    bool ascii_equal(unsigned char a, char b)
    {
        if (a >= 'A' && a <= 'Z') a = static_cast<unsigned char>(a + ('a' - 'A'));
        return a == static_cast<unsigned char>(b);
    }

    bool is_content_length(const unsigned char* p, int n)
    {
        const char key[] = "content-length";
        if (n != 14) return false;
        for (int i = 0; i < n; ++i)
            if (!ascii_equal(p[i], key[i])) return false;
        return true;
    }

    int line_end(const unsigned char* p, int start, int limit)
    {
        for (int i = start; i + 1 < limit; ++i)
            if (p[i] == '\r' && p[i + 1] == '\n') return i;
        return -1;
    }
}

// 0: 完全なメッセージ、1:追加データ待ち、-1:無効。不正・過大な長さを拒絶します。
extern "C" __declspec(dllexport) int mirror_parse_request(
    const unsigned char* data, int length, int* header_length, int* body_length)
{
    if (!data || !header_length || !body_length || length < 0) return -1;
    *header_length = 0;
    *body_length = 0;
    int limit = length < MaxHeader ? length : MaxHeader;
    int end = line_end(data, 0, limit);
    if (end < 0) return length >= MaxHeader ? -1 : 1;
    if (end < 5) return -1;
    int spaces = 0;
    for (int i = 0; i < end; ++i)
    {
        if (data[i] < 0x20 || data[i] > 0x7e) return -1;
        if (data[i] == ' ') ++spaces;
    }
    if (spaces != 2) return -1;

    bool got_length = false;
    int cursor = end + 2;
    while (cursor < limit)
    {
        end = line_end(data, cursor, limit);
        if (end < 0) return length >= MaxHeader ? -1 : 1;
        if (end == cursor)
        {
            *header_length = end + 2;
            return length - *header_length < *body_length ? 1 : 0;
        }
        int colon = cursor;
        for (; colon < end && data[colon] != ':'; ++colon)
            if (data[colon] <= ' ' || data[colon] >= 0x7f) return -1;
        if (colon == cursor || colon == end) return -1;
        if (is_content_length(data + cursor, colon - cursor))
        {
            if (got_length) return -1;
            got_length = true;
            int pos = colon + 1;
            while (pos < end && (data[pos] == ' ' || data[pos] == '\t')) ++pos;
            if (pos == end) return -1;
            int count = 0;
            for (; pos < end && data[pos] >= '0' && data[pos] <= '9'; ++pos)
            {
                const int digit = data[pos] - '0';
                if (count > (MaxBody - digit) / 10) return -1;
                count = count * 10 + digit;
            }
            while (pos < end && (data[pos] == ' ' || data[pos] == '\t')) ++pos;
            if (pos != end) return -1;
            *body_length = count;
        }
        for (int i = colon + 1; i < end; ++i)
            if (data[i] < 0x20 && data[i] != '\t') return -1;
        cursor = end + 2;
    }
    return length >= MaxHeader ? -1 : 1;
}
