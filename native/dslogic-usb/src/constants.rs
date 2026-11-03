#![allow(dead_code)]
use std::time::Duration;

pub const VID: u16 = 0x2A0E;
pub const PID_U3PRO16: u16 = 0x002A;

pub const USB_INTERFACE: u8 = 0;

pub const VENDOR_STRING: &str = "DreamSourceLab";
pub const PRODUCT_STRING: &str = "USB-based DSL Instrument v2";

pub const DSL_REQUIRED_VERSION_MAJOR: u8 = 2;
pub const DSL_HDL_VERSION: u8 = 0x0E;

pub const EP_BULK_OUT: u8 = 2;
pub const EP_BULK_IN: u8 = 6 | 0x80;

pub const CMD_CTL_WR: u8 = 0xB0;
pub const CMD_CTL_RD_PRE: u8 = 0xB1;
pub const CMD_CTL_RD: u8 = 0xB2;

pub const DSL_CTL_FW_VERSION: u8 = 0;
pub const DSL_CTL_HW_STATUS: u8 = 2;
pub const DSL_CTL_INTRDY: u8 = 6;
pub const DSL_CTL_WORDWIDE: u8 = 7;
pub const DSL_CTL_START: u8 = 8;
pub const DSL_CTL_STOP: u8 = 9;
pub const DSL_CTL_BULK_WR: u8 = 10;
pub const DSL_CTL_I2C_REG: u8 = 14;
pub const DSL_CTL_I2C_STATUS: u8 = 15;

pub const CTR0_ADDR: u8 = 0x70;
pub const VTH_ADDR: u8 = 0x78;
pub const ADCC_ADDR: u8 = 0x48;
pub const HDL_VERSION_ADDR: u8 = 0x04;

pub const bmGPIF_DONE: u8 = 1 << 7;
pub const bmFPGA_DONE: u8 = 1 << 6;
pub const bmFPGA_INIT_B: u8 = 1 << 5;
pub const bmSYS_OVERFLOW: u8 = 1 << 4;
pub const bmSYS_CLR: u8 = 1 << 3;

pub const bmWR_INTRDY: u8 = 1 << 7;
pub const bmWR_WORDWIDE: u8 = 1 << 0;
pub const bmFORCE_RDY: u8 = 1 << 1;

pub const TRIG_CHECKID: u32 = 0x55555555;

pub const DSLOGIC_ATOMIC_BITS: u32 = 6;
pub const DSLOGIC_ATOMIC_SAMPLES: u64 = 64;
pub const DSLOGIC_ATOMIC_SIZE: u64 = 8;
pub const SAMPLES_ALIGN: u64 = 1023;

pub const SINGLE_BUFFER_TIME_MS: u64 = 10;
pub const TOTAL_BUFFER_TIME_MS: u64 = 40;
pub const SINGLE_BUFFER_TIME_MS_HS: u64 = 20;
pub const TOTAL_BUFFER_TIME_MS_HS: u64 = 100;

pub const NUM_TRANSFERS_MAX: usize = 64;

pub const TRIG_EN_BIT: u16 = 0;
pub const CLK_TYPE_BIT: u16 = 1;
pub const CLK_EDGE_BIT: u16 = 2;
pub const RLE_MODE_BIT: u16 = 3;
pub const DSO_MODE_BIT: u16 = 4;
pub const HALF_MODE_BIT: u16 = 5;
pub const QUAR_MODE_BIT: u16 = 6;
pub const ANALOG_MODE_BIT: u16 = 7;
pub const FILTER_BIT: u16 = 8;
pub const INSTANT_BIT: u16 = 9;
pub const SLOW_ACQ_BIT: u16 = 10;
pub const STRIG_MODE_BIT: u16 = 11;
pub const STREAM_MODE_BIT: u16 = 12;
pub const LPB_TEST_BIT: u16 = 13;
pub const EXT_TEST_BIT: u16 = 14;
pub const INT_TEST_BIT: u16 = 15;

pub const NUM_TRIGGER_STAGES: usize = 16;

// 当前 D4 / 10 Mbps 链路实测：1.6 V 有大量窄脉冲，2.4 V 连续帧 CRC 正常。
// 只改变分析仪的逻辑判定门限，不改变板端信号电压。
pub const VTH_VOLTAGE: f64 = 2.4;

pub const CTL_TRANSFER_TIMEOUT: Duration = Duration::from_millis(3000);
pub const BULK_TIMEOUT_MS: u32 = 1000;

pub const HW_MAX_SAMPLERATE: u64 = 500_000_000;
pub const HW_MIN_SAMPLERATE: u64 = 10_000;
pub const PRE_DIV: u8 = 5;

pub const HALF_SAMPLERATE: u64 = 500_000_000;
pub const QUARTER_SAMPLERATE: u64 = 1_000_000_000;

// U3Pro16 的触发头长度由设备 USB30 能力决定，USB2 连接下仍为 1024 字节。
// 512 只是 HighSpeed 数据传输的对齐单位，不能用于截断这个设备的触发头。
pub const TRIGGER_HEADER_BYTES: usize = 1024;

pub struct AdcConfigEntry {
    pub dest: u8,
    pub cnt: u8,
    pub delay_ms: u64,
    pub bytes: [u8; 4],
}

pub const ADC_CLK_INIT_500M: &[AdcConfigEntry] = &[
    AdcConfigEntry { dest: ADCC_ADDR + 2, cnt: 1, delay_ms: 0, bytes: [0x01, 0x00, 0x00, 0x00] },
    AdcConfigEntry { dest: ADCC_ADDR,     cnt: 4, delay_ms: 0, bytes: [0x01, 0x61, 0x00, 0x30] },
    AdcConfigEntry { dest: ADCC_ADDR,     cnt: 4, delay_ms: 0, bytes: [0x01, 0x40, 0xF1, 0x46] },
    AdcConfigEntry { dest: ADCC_ADDR,     cnt: 4, delay_ms: 10, bytes: [0x01, 0x62, 0x3D, 0x40] },
];
