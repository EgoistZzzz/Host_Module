use std::time::Duration;

use crate::constants::*;
use crate::control::UsbHandle;

pub struct DslogicDevice {
    pub handle: UsbHandle,
    pub is_usb3: bool,
    pub max_samplerate: u64,
    pub min_samplerate: u64,
    #[allow(dead_code)]
    device: nusb::Device,
}

pub async fn open_device() -> Result<DslogicDevice, String> {
    let devices = nusb::list_devices()
        .await
        .map_err(|e| format!("Failed to list USB devices: {e}"))?;

    let mut found_info = None;
    let mut is_usb3 = false;

    for dev_info in devices {
        if dev_info.vendor_id() == VID && dev_info.product_id() == PID_U3PRO16 {
            let speed = dev_info.speed();
            match speed {
                Some(s) if s >= nusb::Speed::Super => is_usb3 = true,
                None => continue,
                _ => {}
            }
            found_info = Some(dev_info);
            break;
        }
    }

    let dev_info = found_info.ok_or_else(|| {
        format!(
            "DSLogic U3Pro16 (VID {VID:04x}, PID {PID_U3PRO16:04x}) not found"
        )
    })?;
/*
    let product_string = dev_info.product_string().unwrap_or("");
    let manufacturer_string = dev_info.manufacturer_string().unwrap_or("");

    if !manufacturer_string.starts_with(VENDOR_STRING) {
        return Err(format!(
            "FX3 firmware not loaded: expected manufacturer '{VENDOR_STRING}', got '{manufacturer_string}'"
        ));
    }
    if !product_string.starts_with(PRODUCT_STRING) {
        return Err(format!(
            "FX3 firmware not loaded: expected product '{PRODUCT_STRING}', got '{product_string}'"
        ));
    }
        */

    let device = dev_info
        .open()
        .await
        .map_err(|e| format!("Failed to open device: {e}"))?;

    let iface = device
        .detach_and_claim_interface(USB_INTERFACE)
        .await
        .map_err(|e| format!("Failed to claim interface: {e}"))?;

    let handle = UsbHandle { iface };

    let (major, _minor) = handle.rd_fw_version().await?;
    if major != DSL_REQUIRED_VERSION_MAJOR {
        return Err(format!(
            "FX3 firmware version mismatch: expected major {DSL_REQUIRED_VERSION_MAJOR}, got {major}"
        ));
    }

    let hw_status = handle.rd_hw_status().await?;
    if hw_status & bmFPGA_DONE == 0 {
        return Err(format!(
            "FPGA firmware not loaded: bmFPGA_DONE is not set (hw_status={hw_status:#04x})"
        ));
    }

    handle.wr_reg(CTR0_ADDR, 0).await?;

    let hdl_version = handle.read_hdl_version().await?;
    if hdl_version != DSL_HDL_VERSION {
        return Err(format!(
            "FPGA HDL version mismatch: expected {DSL_HDL_VERSION:#04x}, got {hdl_version:#04x}"
        ));
    }

    let vth_raw = (VTH_VOLTAGE / 3.3 * 1.5 / 2.5 * 255.0) as u8;
    handle.wr_reg(VTH_ADDR, vth_raw).await?;

    for cfg in ADC_CLK_INIT_500M {
        if cfg.delay_ms > 0 {
            tokio::time::sleep(Duration::from_millis(cfg.delay_ms)).await;
        }
        handle
            .wr_reg_multi(cfg.dest, &cfg.bytes[..cfg.cnt as usize])
            .await?;
    }

    let (max_sr, min_sr) = if is_usb3 {
        (1_000_000_000_u64, 1_000_000_u64)
    } else {
        (100_000_000_u64, 100_000_u64)
    };

    Ok(DslogicDevice {
        handle,
        is_usb3,
        max_samplerate: max_sr,
        min_samplerate: min_sr,
        device,
    })
}

impl DslogicDevice {
    pub fn is_usb3(&self) -> bool {
        self.is_usb3
    }
}
