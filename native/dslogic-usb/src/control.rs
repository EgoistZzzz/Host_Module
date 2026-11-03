use nusb::transfer::{ControlIn, ControlOut, ControlType, Recipient};
use std::time::Duration;

use crate::constants::*;

pub struct UsbHandle {
    pub iface: nusb::Interface,
}

impl UsbHandle {
    pub async fn control_write(&self, dest: u8, offset: u16, data: &[u8]) -> Result<(), String> {
        let mut cmd = Vec::with_capacity(4 + data.len());
        cmd.push(dest);
        cmd.extend_from_slice(&offset.to_le_bytes());
        cmd.push(data.len() as u8);
        cmd.extend_from_slice(data);

        self.iface
            .control_out(
                ControlOut {
                    control_type: ControlType::Vendor,
                    recipient: Recipient::Device,
                    request: CMD_CTL_WR,
                    value: 0,
                    index: 0,
                    data: &cmd,
                },
                CTL_TRANSFER_TIMEOUT,
            )
            .await
            .map_err(|e| format!("CTL_WR failed: {e}"))?;
        Ok(())
    }

    pub async fn control_read(&self, dest: u8, offset: u16, size: u8) -> Result<Vec<u8>, String> {
        let header = [dest, offset as u8, (offset >> 8) as u8, size];

        self.iface
            .control_out(
                ControlOut {
                    control_type: ControlType::Vendor,
                    recipient: Recipient::Device,
                    request: CMD_CTL_RD_PRE,
                    value: 0,
                    index: 0,
                    data: &header,
                },
                CTL_TRANSFER_TIMEOUT,
            )
            .await
            .map_err(|e| format!("CTL_RD_PRE failed: {e}"))?;

        tokio::time::sleep(Duration::from_millis(10)).await;

        let data = self
            .iface
            .control_in(
                ControlIn {
                    control_type: ControlType::Vendor,
                    recipient: Recipient::Device,
                    request: CMD_CTL_RD,
                    value: 0,
                    index: 0,
                    length: size as u16,
                },
                CTL_TRANSFER_TIMEOUT,
            )
            .await
            .map_err(|e| format!("CTL_RD failed: {e}"))?;

        Ok(data)
    }

    pub async fn wr_reg(&self, addr: u8, value: u8) -> Result<(), String> {
        self.control_write(DSL_CTL_I2C_REG, addr as u16, &[value])
            .await
    }

    pub async fn rd_reg(&self, addr: u8) -> Result<u8, String> {
        let data = self
            .control_read(DSL_CTL_I2C_STATUS, addr as u16, 1)
            .await?;
        Ok(*data.first().unwrap_or(&0))
    }

    pub async fn wr_reg_multi(&self, addr: u8, values: &[u8]) -> Result<(), String> {
        for &v in values {
            self.wr_reg(addr, v).await?;
        }
        Ok(())
    }

    pub async fn rd_hw_status(&self) -> Result<u8, String> {
        let data = self.control_read(DSL_CTL_HW_STATUS, 0, 1).await?;
        Ok(*data.first().unwrap_or(&0))
    }

    pub async fn rd_fw_version(&self) -> Result<(u8, u8), String> {
        let data = self.control_read(DSL_CTL_FW_VERSION, 0, 2).await?;
        Ok((*data.first().unwrap_or(&0), *data.get(1).unwrap_or(&0)))
    }

    pub async fn read_hdl_version(&self) -> Result<u8, String> {
        let data = self
            .control_read(DSL_CTL_I2C_STATUS, 0, HDL_VERSION_ADDR + 1)
            .await?;
        Ok(data[HDL_VERSION_ADDR as usize])
    }

    pub async fn send_command(&self, dest: u8) -> Result<(), String> {
        self.control_write(dest, 0, &[]).await
    }

    pub async fn wait_sys_clr(&self) -> Result<(), String> {
        let deadline = tokio::time::Instant::now() + Duration::from_secs(5);
        loop {
            let status = self.rd_hw_status().await?;
            if status & bmSYS_CLR != 0 {
                return Ok(());
            }
            if tokio::time::Instant::now() >= deadline {
                return Err("Timed out waiting for FPGA bmSYS_CLR; close DSView and reconnect the device".into());
            }
            tokio::time::sleep(Duration::from_millis(1)).await;
        }
    }
}
