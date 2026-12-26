#pragma once

#include <string>
#include <array>
#include <cstdint>

namespace jdsp
{
    struct DspConfig
    {
        // Master
        bool master_enable = true;
        float master_postgain = 0.0f;
        float master_limthreshold = 0.0f;
        float master_limrelease = 60.0f;

        // Dynamic Bass Boost
        bool bass_enable = false;
        float bass_maxgain = 5.0f;

        // Vacuum Tube
        bool tube_enable = false;
        float tube_pregain = 200.0f;

        // Multimodal FIR/IIR EQ
        bool tone_enable = false;
        int tone_filtertype = 0;
        int tone_interpolation = 0;
        std::string tone_eq = "25.0;40.0;63.0;100.0;160.0;250.0;400.0;630.0;1000.0;1600.0;2500.0;4000.0;6300.0;10000.0;16000.0;0;0;0;0;0;0;0;0;0;0;0;0;0;0;0";

        // Arbitrary GraphicEQ
        bool graphiceq_enable = false;
        std::string graphiceq_param = "GraphicEQ: 25 0; 40 0; 63 0; 100 0; 160 0; 250 0; 400 0; 630 0; 1000 0; 1600 0; 2500 0; 4000 0; 6300 0; 10000 0; 16000 0";

        // Multiband Compander
        bool compander_enable = false;
        int compander_granularity = 2;
        float compander_timeconstant = 0.22f;
        int compander_time_freq_transforms = 0;
        std::string compander_response = "95.0;200.0;400.0;800.0;1600.0;3400.0;7500.0;0;0;0;0;0;0;0";

        // Convolver
        bool convolver_enable = false;
        std::string convolver_file;
        std::string convolver_samplerate_files;
        int convolver_optimization_mode = 0;
        std::string convolver_waveform_edit = "-80;-100;0;0;0;0";

        // ViPER-DDC
        bool ddc_enable = false;
        std::string ddc_file;

        // Stereo Enhancement
        bool stereowide_enable = false;
        float stereowide_level = 60.0f;

        // Crossfeed
        bool crossfeed_enable = false;
        int crossfeed_mode = 0;
        int crossfeed_bs2b_fcut = 700;
        int crossfeed_bs2b_feed = 60;

        // Reverb (Progenitor 2 / sf_advancereverb)
        bool reverb_enable = false;
        float reverb_bassboost = 0.25f;
        float reverb_decay = 2.1f;
        float reverb_delay = 0.0f;
        float reverb_finaldry = -7.0f;
        float reverb_finalwet = -9.0f;
        float reverb_lfo_spin = 0.7f;
        float reverb_lfo_wander = 0.3f;
        int reverb_lpf_bass = 600;
        int reverb_lpf_damp = 9000;
        int reverb_lpf_input = 18000;
        int reverb_lpf_output = 17000;
        int reverb_osf = 1;
        float reverb_reflection_amount = 0.3f;
        float reverb_reflection_factor = 1.0f;
        float reverb_reflection_width = 0.7f;
        float reverb_wet = -8.0f;
        float reverb_width = 1.0f;

        // Liveprog EEL2
        bool liveprog_enable = false;
        std::string liveprog_file;

        static DspConfig fromConfString(const std::string& content);
        static DspConfig loadFromFile(const std::wstring& path);
        std::string toConfString() const;
    };
}
