#![allow(non_upper_case_globals)]

mod arm;
mod constants;
mod control;
mod device;
mod stream;

use std::io::Write;
use std::sync::Arc;

use tokio::sync::Mutex;

pub use device::DslogicDevice;
pub use constants::VTH_VOLTAGE;

#[derive(Debug, Clone)]
pub struct Block {
    pub words: Vec<u64>,
    pub samples: u64,
}

pub struct DslogicCapture {
    cancel: Arc<tokio::sync::Notify>,
    stream_handle: stream::StreamHandle,
    handle: Arc<Mutex<control::UsbHandle>>,
}

impl DslogicCapture {
    /// Stop acquisition: abort the FPGA, drain in-flight USB transfers, then
    /// halt the GPIF so the device stops streaming (and its LED stops flashing).
    /// Mirrors DSView's `dsl_dev_acquisition_stop`.
    pub async fn stop(&mut self) {
        // 1. Tell the FPGA to abort the current acquisition.
        if let Err(e) = self
            .handle
            .lock()
            .await
            .wr_reg(constants::CTR0_ADDR, constants::bmFORCE_RDY)
            .await
        {
            eprintln!("stop: CTR0 bmFORCE_RDY write failed: {e}");
        }

        // 2. Cancel the streaming task / in-flight USB transfers and wait for it.
        self.cancel.notify_one();
        self.stream_handle.join().await;

        // 3. Halt the GPIF so the device stops streaming.
        if let Err(e) = self
            .handle
            .lock()
            .await
            .send_command(constants::DSL_CTL_STOP)
            .await
        {
            eprintln!("stop: DSL_CTL_STOP failed: {e}");
        }
    }

    pub async fn recv_block(&mut self) -> Option<Result<Block, String>> {
        self.stream_handle.block_receiver().recv().await
    }

    pub async fn check_overflow(&self) -> Result<(), String> {
        let status = self.handle.lock().await.rd_hw_status().await?;
        if status & constants::bmSYS_OVERFLOW != 0 {
            return Err("DSLogic FPGA sample buffer overflow; stop and lower capture samplerate or use a USB 3 port".into());
        }
        Ok(())
    }
}

pub struct DslogicConfig {
    pub channel: u8,
    pub sample_rate: u64,
    pub limit_samples: u64,
}

pub async fn open_device() -> Result<DslogicDevice, String> {
    device::open_device().await
}

pub async fn start_capture(
    dev: DslogicDevice,
    config: DslogicConfig,
) -> Result<DslogicCapture, String> {
    let DslogicDevice {
        handle,
        is_usb3,
        max_samplerate,
        min_samplerate,
        ..
    } = dev;

    if config.sample_rate < min_samplerate || config.sample_rate > max_samplerate {
        return Err(format!(
            "Sample rate {} Hz out of range [{}, {}]",
            config.sample_rate, min_samplerate, max_samplerate
        ));
    }

    if config.channel > 15 {
        return Err(format!("Channel {} out of range [0, 15]", config.channel));
    }

    let en_ch_num: u64 = 1;
    let ch_en_l: u16 = 1u16 << config.channel;

    // The arm blob's capture count (cnt_l/cnt_h) is the FPGA's real sample
    // target: actual_samples = (limit_samples + 1023) & !1023, cnt = actual >> 4.
    // limit_samples == 0 arms the FPGA for ZERO samples, so it never streams
    // (not even the trigger header). For free-running stream capture pick a
    // large count; cnt must fit in 32 bits, so cap actual_samples accordingly.
    let limit_samples = if config.limit_samples == 0 {
        let max_actual: u64 = ((u32::MAX as u64) << 4) & !constants::SAMPLES_ALIGN;
        config.sample_rate.saturating_mul(600).min(max_actual)
    } else {
        config.limit_samples
    };

    let actual_samples = (limit_samples + constants::SAMPLES_ALIGN) & !constants::SAMPLES_ALIGN;
    eprintln!(
        "  limit_samples={limit_samples}, actual_samples={actual_samples}, cnt={}",
        actual_samples >> 4
    );

    let setting = arm::build_arm_setting(ch_en_l, en_ch_num, config.sample_rate, limit_samples);

    eprintln!("  Sending DSL_CTL_STOP (abort previous run)...");
    handle
        .send_command(constants::DSL_CTL_STOP)
        .await?;

    // DSView dsl_fpga_arm explicitly switches GPIF to 16-bit words for USB 2.
    // The reference Rust capture normally uses USB 3; keep the HighSpeed path explicit.
    if !is_usb3 {
        handle.control_write(constants::DSL_CTL_WORDWIDE, 0, &[constants::bmWR_WORDWIDE]).await?;
    }

    {
        let arm_bytes = arm::setting_as_bytes(&setting);
        let size_words = arm::setting_size_words();

        eprintln!("  Arming FPGA: BULK_WR size={size_words} words ({} bytes)...", arm_bytes.len());
        handle
            .control_write(constants::DSL_CTL_BULK_WR, 0, &[
                size_words as u8,
                (size_words >> 8) as u8,
                0,
            ])
            .await?;

        eprintln!("  Waiting for bmSYS_CLR...");
        handle.wait_sys_clr().await?;

        eprintln!("  Writing arm blob to EP2 OUT...");
        let ep = handle.iface
            .endpoint::<nusb::transfer::Bulk, nusb::transfer::Out>(constants::EP_BULK_OUT)
            .map_err(|e| format!("Failed to open EP2 OUT: {e}"))?;

        let mut writer = nusb::io::EndpointWrite::new(ep, arm_bytes.len());
        writer.write_all(arm_bytes).map_err(|e| format!("Failed to write arm blob: {e}"))?;
        writer.flush_end().map_err(|e| format!("Failed to flush arm blob: {e}"))?;

        eprintln!("  Sending DSL_CTL_INTRDY...");
        handle
            .control_write(constants::DSL_CTL_INTRDY, 0, &[constants::bmWR_INTRDY])
            .await?;

        let hw_status = handle.rd_hw_status().await?;
        eprintln!("  HW status after arm: {hw_status:#04x}");
        if hw_status & constants::bmGPIF_DONE == 0 {
            return Err(format!(
                "Arm FPGA failed: bmGPIF_DONE not set (hw_status={hw_status:#04x})"
            ));
        }
    }

    let handle = Arc::new(Mutex::new(handle));
    let cancel = Arc::new(tokio::sync::Notify::new());

    // start_streaming submits all EP6 IN transfers and only then sends
    // DSL_CTL_START — the device emits the trigger header as its first bytes
    // and drops it if no IN transfer is already queued.
    let stream_handle = stream::start_streaming(
        handle.clone(),
        cancel.clone(),
        config.sample_rate,
        en_ch_num,
        is_usb3,
    )
    .await?;

    Ok(DslogicCapture {
        cancel,
        stream_handle,
        handle,
    })
}
