use crate::constants::*;

#[repr(C, packed)]
pub struct DslSetting {
    pub sync: u32,
    pub mode_header: u16,
    pub mode: u16,
    pub divider_header: u16,
    pub div_l: u16,
    pub div_h: u16,
    pub count_header: u16,
    pub cnt_l: u16,
    pub cnt_h: u16,
    pub trig_pos_header: u16,
    pub tpos_l: u16,
    pub tpos_h: u16,
    pub trig_glb_header: u16,
    pub trig_glb: u16,
    pub dso_count_header: u16,
    pub dso_cnt_l: u16,
    pub dso_cnt_h: u16,
    pub ch_en_header: u16,
    pub ch_en_l: u16,
    pub ch_en_h: u16,
    pub fgain_header: u16,
    pub fgain: u16,
    pub trig_header: u16,
    pub trig_mask0: [u16; NUM_TRIGGER_STAGES],
    pub trig_mask1: [u16; NUM_TRIGGER_STAGES],
    pub trig_value0: [u16; NUM_TRIGGER_STAGES],
    pub trig_value1: [u16; NUM_TRIGGER_STAGES],
    pub trig_edge0: [u16; NUM_TRIGGER_STAGES],
    pub trig_edge1: [u16; NUM_TRIGGER_STAGES],
    pub trig_logic0: [u16; NUM_TRIGGER_STAGES],
    pub trig_logic1: [u16; NUM_TRIGGER_STAGES],
    pub trig_count: [u32; NUM_TRIGGER_STAGES],
    pub end_sync: u32,
}

pub fn compute_bytes_per_ms(sample_rate: u64, en_ch_num: u64) -> u64 {
    (sample_rate as f64 / 1000.0 * en_ch_num as f64 / 8.0).ceil() as u64
}

pub fn build_arm_setting(
    ch_enable_bitmap: u16,
    en_ch_num: u64,
    cur_samplerate: u64,
    limit_samples: u64,
) -> DslSetting {
    let mut setting = DslSetting {
        sync: 0xf5a5_f5a5,
        mode_header: 0x0001,
        mode: 0,
        divider_header: 0x0102,
        div_l: 0,
        div_h: 0,
        count_header: 0x0302,
        cnt_l: 0,
        cnt_h: 0,
        trig_pos_header: 0x0502,
        tpos_l: 0,
        tpos_h: 0,
        trig_glb_header: 0x0701,
        trig_glb: 0,
        dso_count_header: 0x0802,
        dso_cnt_l: 0,
        dso_cnt_h: 0,
        ch_en_header: 0x0a02,
        ch_en_l: ch_enable_bitmap,
        ch_en_h: 0,
        fgain_header: 0x0c01,
        fgain: 0,
        trig_header: 0x40a0,
        trig_mask0: [0xFFFF; NUM_TRIGGER_STAGES],
        trig_mask1: [0xFFFF; NUM_TRIGGER_STAGES],
        trig_value0: [0; NUM_TRIGGER_STAGES],
        trig_value1: [0; NUM_TRIGGER_STAGES],
        trig_edge0: [0; NUM_TRIGGER_STAGES],
        trig_edge1: [0; NUM_TRIGGER_STAGES],
        trig_logic0: [2; NUM_TRIGGER_STAGES],
        trig_logic1: [2; NUM_TRIGGER_STAGES],
        trig_count: [0; NUM_TRIGGER_STAGES],
        end_sync: 0xfa5a_fa5a,
    };

    setting.mode |= (cur_samplerate == HALF_SAMPLERATE) as u16 * (1 << HALF_MODE_BIT);
    setting.mode |= (cur_samplerate == QUARTER_SAMPLERATE) as u16 * (1 << QUAR_MODE_BIT);
    setting.mode |= 1 << STREAM_MODE_BIT;

    let bpm = compute_bytes_per_ms(cur_samplerate, en_ch_num);
    if bpm < 1024 {
        setting.mode |= 1 << SLOW_ACQ_BIT;
    }

    let mut tmp: u32 =
        (HW_MAX_SAMPLERATE as f64 / cur_samplerate as f64).ceil() as u32;

    let div_h_raw: u32 = if tmp >= PRE_DIV as u32 {
        PRE_DIV as u32 - 1
    } else {
        tmp - 1
    };
    setting.div_h = ((div_h_raw << 8) & 0xFF00) as u16;
    tmp = (tmp as f64 / PRE_DIV as f64).ceil() as u32;
    setting.div_l = (tmp & 0x0000_FFFF) as u16;
    setting.div_h |= (tmp >> 16) as u16;

    let actual_samples = (limit_samples + SAMPLES_ALIGN) & !SAMPLES_ALIGN;
    let tmp_cnt = actual_samples >> 4;
    setting.cnt_l = (tmp_cnt & 0x0000_FFFF) as u16;
    setting.cnt_h = (tmp_cnt >> 16) as u16;
    setting.dso_cnt_l = setting.cnt_l;
    setting.dso_cnt_h = setting.cnt_h;

    let tpos = DSLOGIC_ATOMIC_SAMPLES as u32;
    setting.tpos_l = (tpos & 0xFFFF) as u16;
    setting.tpos_h = (tpos >> 16) as u16;

    setting.trig_glb = (en_ch_num as u16 & 0x1F) << 8;

    setting.ch_en_l = ch_enable_bitmap;
    setting.ch_en_h = 0;
    setting.fgain = 0;

    for i in 0..NUM_TRIGGER_STAGES {
        if i > 0 {
            setting.trig_mask0[i] = 0xFFFF;
            setting.trig_mask1[i] = 0xFFFF;
            setting.trig_value0[i] = 0;
            setting.trig_value1[i] = 0;
            setting.trig_edge0[i] = 0;
            setting.trig_edge1[i] = 0;
            setting.trig_logic0[i] = 2;
            setting.trig_logic1[i] = 2;
            setting.trig_count[i] = 0;
        }
    }
    setting.trig_mask0[0] = 0xFFFF;
    setting.trig_mask1[0] = 0xFFFF;
    setting.trig_value0[0] = 0;
    setting.trig_value1[0] = 0;
    setting.trig_edge0[0] = 0;
    setting.trig_edge1[0] = 0;
    setting.trig_logic0[0] = 2;
    setting.trig_logic1[0] = 2;
    setting.trig_count[0] = 0;

    setting
}

pub fn setting_as_bytes(setting: &DslSetting) -> &[u8] {
    let ptr = setting as *const DslSetting as *const u8;
    let len = core::mem::size_of::<DslSetting>();
    unsafe { core::slice::from_raw_parts(ptr, len) }
}

pub fn setting_size_words() -> u16 {
    (core::mem::size_of::<DslSetting>() / 2) as u16
}
