#include "DspConfig.h"
#include <windows.h>
#include <sstream>
#include <cstdlib>
#include <cstdio>
#include <cctype>
#include <clocale>
#include <algorithm>
#include <vector>

namespace jdsp
{
    static std::string trim(const std::string& s)
    {
        size_t start = 0;
        while (start < s.size() && std::isspace(static_cast<unsigned char>(s[start])))
            ++start;
        size_t end = s.size();
        while (end > start && std::isspace(static_cast<unsigned char>(s[end - 1])))
            --end;
        return s.substr(start, end - start);
    }

    static std::string unquote(const std::string& s)
    {
        std::string t = trim(s);
        if (t.size() >= 2 && t.front() == '"' && t.back() == '"')
            return t.substr(1, t.size() - 2);
        return t;
    }

    static bool parseBool(const std::string& v, bool fallback)
    {
        std::string t = unquote(v);
        std::transform(t.begin(), t.end(), t.begin(), [](unsigned char c) { return static_cast<char>(std::tolower(c)); });
        if (t == "true" || t == "1" || t == "yes" || t == "on") return true;
        if (t == "false" || t == "0" || t == "no" || t == "off") return false;
        return fallback;
    }

    static double parseDoubleC(const std::string& v, double fallback)
    {
        std::string t = unquote(v);
        if (t.empty()) return fallback;
        char* end = nullptr;
        double val = std::strtod(t.c_str(), &end);
        if (end == t.c_str()) return fallback;
        return val;
    }

    static int parseIntC(const std::string& v, int fallback)
    {
        std::string t = unquote(v);
        if (t.empty()) return fallback;
        char* end = nullptr;
        long val = std::strtol(t.c_str(), &end, 10);
        if (end == t.c_str()) return fallback;
        return static_cast<int>(val);
    }

    DspConfig DspConfig::fromConfString(const std::string& content)
    {
        DspConfig cfg;
        std::istringstream iss(content);
        std::string line;
        while (std::getline(iss, line))
        {
            if (!line.empty() && line.back() == '\r') line.pop_back();
            std::string trimmed = trim(line);
            if (trimmed.empty() || trimmed[0] == '#' || trimmed[0] == ';')
                continue;
            size_t eq = trimmed.find('=');
            if (eq == std::string::npos) continue;
            std::string key = trim(trimmed.substr(0, eq));
            std::string val = trim(trimmed.substr(eq + 1));

            if (key == "master_enable") cfg.master_enable = parseBool(val, cfg.master_enable);
            else if (key == "master_postgain") cfg.master_postgain = static_cast<float>(parseDoubleC(val, cfg.master_postgain));
            else if (key == "master_limthreshold") cfg.master_limthreshold = static_cast<float>(parseDoubleC(val, cfg.master_limthreshold));
            else if (key == "master_limrelease") cfg.master_limrelease = static_cast<float>(parseDoubleC(val, cfg.master_limrelease));

            else if (key == "bass_enable") cfg.bass_enable = parseBool(val, cfg.bass_enable);
            else if (key == "bass_maxgain") cfg.bass_maxgain = static_cast<float>(parseDoubleC(val, cfg.bass_maxgain));

            else if (key == "tube_enable") cfg.tube_enable = parseBool(val, cfg.tube_enable);
            else if (key == "tube_pregain") cfg.tube_pregain = static_cast<float>(parseDoubleC(val, cfg.tube_pregain));

            else if (key == "tone_enable") cfg.tone_enable = parseBool(val, cfg.tone_enable);
            else if (key == "tone_filtertype") cfg.tone_filtertype = parseIntC(val, cfg.tone_filtertype);
            else if (key == "tone_interpolation") cfg.tone_interpolation = parseIntC(val, cfg.tone_interpolation);
            else if (key == "tone_eq") cfg.tone_eq = unquote(val);

            else if (key == "graphiceq_enable") cfg.graphiceq_enable = parseBool(val, cfg.graphiceq_enable);
            else if (key == "graphiceq_param") cfg.graphiceq_param = unquote(val);

            else if (key == "compander_enable") cfg.compander_enable = parseBool(val, cfg.compander_enable);
            else if (key == "compander_granularity") cfg.compander_granularity = parseIntC(val, cfg.compander_granularity);
            else if (key == "compander_timeconstant") cfg.compander_timeconstant = static_cast<float>(parseDoubleC(val, cfg.compander_timeconstant));
            else if (key == "compander_time_freq_transforms") cfg.compander_time_freq_transforms = parseIntC(val, cfg.compander_time_freq_transforms);
            else if (key == "compander_response") cfg.compander_response = unquote(val);

            else if (key == "convolver_enable") cfg.convolver_enable = parseBool(val, cfg.convolver_enable);
            else if (key == "convolver_file") cfg.convolver_file = unquote(val);
            else if (key == "convolver_samplerate_files") cfg.convolver_samplerate_files = unquote(val);
            else if (key == "convolver_optimization_mode") cfg.convolver_optimization_mode = parseIntC(val, cfg.convolver_optimization_mode);
            else if (key == "convolver_waveform_edit") cfg.convolver_waveform_edit = unquote(val);

            else if (key == "ddc_enable") cfg.ddc_enable = parseBool(val, cfg.ddc_enable);
            else if (key == "ddc_file") cfg.ddc_file = unquote(val);

            else if (key == "stereowide_enable") cfg.stereowide_enable = parseBool(val, cfg.stereowide_enable);
            else if (key == "stereowide_level") cfg.stereowide_level = static_cast<float>(parseDoubleC(val, cfg.stereowide_level));

            else if (key == "crossfeed_enable") cfg.crossfeed_enable = parseBool(val, cfg.crossfeed_enable);
            else if (key == "crossfeed_mode") cfg.crossfeed_mode = parseIntC(val, cfg.crossfeed_mode);
            else if (key == "crossfeed_bs2b_fcut") cfg.crossfeed_bs2b_fcut = parseIntC(val, cfg.crossfeed_bs2b_fcut);
            else if (key == "crossfeed_bs2b_feed") cfg.crossfeed_bs2b_feed = parseIntC(val, cfg.crossfeed_bs2b_feed);

            else if (key == "reverb_enable") cfg.reverb_enable = parseBool(val, cfg.reverb_enable);
            else if (key == "reverb_bassboost") cfg.reverb_bassboost = static_cast<float>(parseDoubleC(val, cfg.reverb_bassboost));
            else if (key == "reverb_decay") cfg.reverb_decay = static_cast<float>(parseDoubleC(val, cfg.reverb_decay));
            else if (key == "reverb_delay") cfg.reverb_delay = static_cast<float>(parseDoubleC(val, cfg.reverb_delay));
            else if (key == "reverb_finaldry") cfg.reverb_finaldry = static_cast<float>(parseDoubleC(val, cfg.reverb_finaldry));
            else if (key == "reverb_finalwet") cfg.reverb_finalwet = static_cast<float>(parseDoubleC(val, cfg.reverb_finalwet));
            else if (key == "reverb_lfo_spin") cfg.reverb_lfo_spin = static_cast<float>(parseDoubleC(val, cfg.reverb_lfo_spin));
            else if (key == "reverb_lfo_wander") cfg.reverb_lfo_wander = static_cast<float>(parseDoubleC(val, cfg.reverb_lfo_wander));
            else if (key == "reverb_lpf_bass") cfg.reverb_lpf_bass = parseIntC(val, cfg.reverb_lpf_bass);
            else if (key == "reverb_lpf_damp") cfg.reverb_lpf_damp = parseIntC(val, cfg.reverb_lpf_damp);
            else if (key == "reverb_lpf_input") cfg.reverb_lpf_input = parseIntC(val, cfg.reverb_lpf_input);
            else if (key == "reverb_lpf_output") cfg.reverb_lpf_output = parseIntC(val, cfg.reverb_lpf_output);
            else if (key == "reverb_osf") cfg.reverb_osf = parseIntC(val, cfg.reverb_osf);
            else if (key == "reverb_reflection_amount") cfg.reverb_reflection_amount = static_cast<float>(parseDoubleC(val, cfg.reverb_reflection_amount));
            else if (key == "reverb_reflection_factor") cfg.reverb_reflection_factor = static_cast<float>(parseDoubleC(val, cfg.reverb_reflection_factor));
            else if (key == "reverb_reflection_width") cfg.reverb_reflection_width = static_cast<float>(parseDoubleC(val, cfg.reverb_reflection_width));
            else if (key == "reverb_wet") cfg.reverb_wet = static_cast<float>(parseDoubleC(val, cfg.reverb_wet));
            else if (key == "reverb_width") cfg.reverb_width = static_cast<float>(parseDoubleC(val, cfg.reverb_width));

            else if (key == "liveprog_enable") cfg.liveprog_enable = parseBool(val, cfg.liveprog_enable);
            else if (key == "liveprog_file") cfg.liveprog_file = unquote(val);
        }
        return cfg;
    }

    DspConfig DspConfig::loadFromFile(const std::wstring& path)
    {
        HANDLE h = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
            nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
        if (h == INVALID_HANDLE_VALUE)
        {
            return DspConfig{};
        }
        LARGE_INTEGER sz{};
        if (!GetFileSizeEx(h, &sz) || sz.QuadPart <= 0 || sz.QuadPart > 1024 * 1024)
        {
            CloseHandle(h);
            return DspConfig{};
        }
        std::string content(static_cast<size_t>(sz.QuadPart), '\0');
        DWORD readBytes = 0;
        BOOL ok = ReadFile(h, content.data(), static_cast<DWORD>(content.size()), &readBytes, nullptr);
        CloseHandle(h);
        if (!ok) return DspConfig{};
        content.resize(readBytes);
        return fromConfString(content);
    }

    std::string DspConfig::toConfString() const
    {
        char buf[256];
        auto f = [&](const char* fmt, double v) {
            std::snprintf(buf, sizeof(buf), fmt, v);
            return std::string(buf);
        };
        std::ostringstream oss;
        oss << "bass_enable=" << (bass_enable ? "true" : "false") << "\n";
        oss << "bass_maxgain=" << f("%.4f", bass_maxgain) << "\n";
        oss << "compander_enable=" << (compander_enable ? "true" : "false") << "\n";
        oss << "compander_granularity=" << compander_granularity << "\n";
        oss << "compander_timeconstant=" << f("%.4f", compander_timeconstant) << "\n";
        oss << "compander_time_freq_transforms=" << compander_time_freq_transforms << "\n";
        oss << "compander_response=\"" << compander_response << "\"\n";
        oss << "convolver_enable=" << (convolver_enable ? "true" : "false") << "\n";
        oss << "convolver_file=\"" << convolver_file << "\"\n";
        oss << "convolver_optimization_mode=" << convolver_optimization_mode << "\n";
        oss << "convolver_waveform_edit=\"" << convolver_waveform_edit << "\"\n";
        oss << "crossfeed_bs2b_fcut=" << crossfeed_bs2b_fcut << "\n";
        oss << "crossfeed_bs2b_feed=" << crossfeed_bs2b_feed << "\n";
        oss << "crossfeed_enable=" << (crossfeed_enable ? "true" : "false") << "\n";
        oss << "crossfeed_mode=" << crossfeed_mode << "\n";
        oss << "ddc_enable=" << (ddc_enable ? "true" : "false") << "\n";
        oss << "ddc_file=\"" << ddc_file << "\"\n";
        oss << "reverb_bassboost=" << f("%.5f", reverb_bassboost) << "\n";
        oss << "reverb_decay=" << f("%.5f", reverb_decay) << "\n";
        oss << "reverb_delay=" << f("%.5f", reverb_delay) << "\n";
        oss << "reverb_enable=" << (reverb_enable ? "true" : "false") << "\n";
        oss << "reverb_finaldry=" << f("%.5f", reverb_finaldry) << "\n";
        oss << "reverb_finalwet=" << f("%.5f", reverb_finalwet) << "\n";
        oss << "reverb_lfo_spin=" << f("%.5f", reverb_lfo_spin) << "\n";
        oss << "reverb_lfo_wander=" << f("%.5f", reverb_lfo_wander) << "\n";
        oss << "reverb_lpf_bass=" << reverb_lpf_bass << "\n";
        oss << "reverb_lpf_damp=" << reverb_lpf_damp << "\n";
        oss << "reverb_lpf_input=" << reverb_lpf_input << "\n";
        oss << "reverb_lpf_output=" << reverb_lpf_output << "\n";
        oss << "reverb_osf=" << reverb_osf << "\n";
        oss << "reverb_reflection_amount=" << f("%.5f", reverb_reflection_amount) << "\n";
        oss << "reverb_reflection_factor=" << f("%.5f", reverb_reflection_factor) << "\n";
        oss << "reverb_reflection_width=" << f("%.5f", reverb_reflection_width) << "\n";
        oss << "reverb_wet=" << f("%.5f", reverb_wet) << "\n";
        oss << "reverb_width=" << f("%.5f", reverb_width) << "\n";
        oss << "liveprog_enable=" << (liveprog_enable ? "true" : "false") << "\n";
        oss << "liveprog_file=\"" << liveprog_file << "\"\n";
        oss << "master_enable=" << (master_enable ? "true" : "false") << "\n";
        oss << "master_limrelease=" << f("%.4f", master_limrelease) << "\n";
        oss << "master_limthreshold=" << f("%.4f", master_limthreshold) << "\n";
        oss << "master_postgain=" << f("%.4f", master_postgain) << "\n";
        oss << "stereowide_enable=" << (stereowide_enable ? "true" : "false") << "\n";
        oss << "stereowide_level=" << f("%.4f", stereowide_level) << "\n";
        oss << "graphiceq_enable=" << (graphiceq_enable ? "true" : "false") << "\n";
        oss << "graphiceq_param=\"" << graphiceq_param << "\"\n";
        oss << "tone_enable=" << (tone_enable ? "true" : "false") << "\n";
        oss << "tone_eq=\"" << tone_eq << "\"\n";
        oss << "tone_filtertype=" << tone_filtertype << "\n";
        oss << "tone_interpolation=" << tone_interpolation << "\n";
        oss << "tube_enable=" << (tube_enable ? "true" : "false") << "\n";
        oss << "tube_pregain=" << f("%.4f", tube_pregain) << "\n";
        if (!convolver_samplerate_files.empty())
            oss << "convolver_samplerate_files=\"" << convolver_samplerate_files << "\"\n";
        return oss.str();
    }
}
