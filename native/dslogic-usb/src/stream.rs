use std::sync::Arc;

use nusb::Endpoint;
use nusb::transfer::{Bulk, In};
use tokio::sync::{Mutex, mpsc};

use crate::Block;
use crate::arm::compute_bytes_per_ms;
use crate::constants::*;
use crate::control::UsbHandle;

const MAX_BLOCK_WORDS: usize = 16384;

pub struct StreamHandle {
    block_rx: mpsc::Receiver<Result<Block, String>>,
    task: tokio::task::JoinHandle<()>,
}

impl StreamHandle {
    pub fn block_receiver(&mut self) -> &mut mpsc::Receiver<Result<Block, String>> {
        &mut self.block_rx
    }

    /// Wait for the streaming task to finish (after cancellation).
    pub async fn join(&mut self) {
        let _ = (&mut self.task).await;
    }
}

pub async fn start_streaming(
    handle: Arc<Mutex<UsbHandle>>,
    cancel: Arc<tokio::sync::Notify>,
    cur_samplerate: u64,
    en_ch_num: u64,
    is_usb3: bool,
) -> Result<StreamHandle, String> {
    let header_size = TRIGGER_HEADER_BYTES;

    let single_buf_time = if is_usb3 {
        SINGLE_BUFFER_TIME_MS
    } else {
        SINGLE_BUFFER_TIME_MS_HS
    };
    let total_buf_time = if is_usb3 {
        TOTAL_BUFFER_TIME_MS
    } else {
        TOTAL_BUFFER_TIME_MS_HS
    };

    let bpm = compute_bytes_per_ms(cur_samplerate, en_ch_num);
    let buffer_size = {
        let s = single_buf_time * bpm;
        if is_usb3 {
            ((s + 1023) / 1024 * 1024) as usize
        } else {
            ((s + 511) / 512 * 512) as usize
        }
    };

    let num_transfers = {
        let n = (total_buf_time as f64 * bpm as f64 / buffer_size as f64).ceil() as usize;
        n.min(NUM_TRANSFERS_MAX).max(2)
    };

    let (block_tx, block_rx) = mpsc::channel(32);

    let mut endpoint = {
        let iface = &handle.lock().await.iface;
        iface
            .endpoint::<Bulk, In>(EP_BULK_IN)
            .map_err(|e| format!("Failed to open EP6 IN: {e}"))?
    };

    // DSView (dsl_start_transfers) submits the header transfer AND every data
    // transfer *before* DSL_CTL_START is sent. The device emits the trigger
    // header as its first bytes the instant it starts; if no IN transfer is
    // already queued the header is lost and the stream never advances.
    let header_buf = endpoint.allocate(header_size);
    endpoint.submit(header_buf);
    for _ in 0..num_transfers {
        let buf = endpoint.allocate(buffer_size);
        endpoint.submit(buf);
    }
    eprintln!(
        "  Submitted {} EP6 IN transfers (1 header {header_size} B + {num_transfers} data {buffer_size} B)",
        num_transfers + 1
    );

    eprintln!("  Sending DSL_CTL_START...");
    handle.lock().await.send_command(DSL_CTL_START).await?;

    let task = tokio::spawn(async move {
        run_data_stream(endpoint, block_tx, cancel).await;
    });

    Ok(StreamHandle { block_rx, task })
}

async fn run_data_stream(
    mut endpoint: Endpoint<Bulk, In>,
    block_tx: mpsc::Sender<Result<Block, String>>,
    cancel: Arc<tokio::sync::Notify>,
) {
    tokio::pin! {
        let cancel_fut = cancel.notified();
    }

    let mut words: Vec<u64> = Vec::with_capacity(MAX_BLOCK_WORDS);
    let mut got_header = false;
    let mut total_bytes: u64 = 0;
    let mut data_completions: u64 = 0;
    let mut assembler = WordAssembler::default();
    let mut failure = None;
    let mut cancelled = false;

    loop {
        if endpoint.pending() == 0 {
            failure = Some("All EP6 IN transfers drained".to_string());
            break;
        }

        tokio::select! {
            _ = &mut cancel_fut => {
                cancelled = true;
                break;
            }
            completion = endpoint.next_complete() => {
                let nusb::transfer::Completion { buffer, actual_len, status } = completion;

                if let Err(e) = status {
                    failure = Some(format!("EP6 IN transfer error: {e:?} ({actual_len} bytes); discontinuous samples rejected"));
                    break;
                }

                if !got_header {
                    got_header = true;
                    if let Err(error) = validate_trigger_header(&buffer[..actual_len]) {
                        failure = Some(error);
                        break;
                    }
                    eprintln!(
                        "  Trigger header OK (check_id={TRIG_CHECKID:#010x}, {actual_len} bytes). Streaming..."
                    );
                    // The header transfer is one-shot in DSView; do not resubmit.
                    // `buffer` is dropped here, leaving `num_transfers` data
                    // transfers in flight.
                    continue;
                }

                data_completions += 1;
                total_bytes += actual_len as u64;

                let before = words.len();
                assembler.append(&buffer[..actual_len], &mut words);
                if data_completions <= 5 || data_completions % 200 == 0 {
                    eprintln!(
                        "Data #{data_completions}: {actual_len} bytes (+{} words, {total_bytes} bytes total)",
                        words.len() - before
                    );
                }

                // Resubmit this buffer to keep the stream continuous.
                endpoint.submit(buffer);

                if words.len() >= MAX_BLOCK_WORDS {
                    let samples = words.len() as u64 * DSLOGIC_ATOMIC_SAMPLES;
                    let block = Block {
                            words: std::mem::take(&mut words),
                            samples,
                        };
                    // Cancellation must also interrupt a full downstream queue.
                    let delivered = tokio::select! {
                        _ = &mut cancel_fut => false,
                        result = block_tx.send(Ok(block)) => result.is_ok(),
                    };
                    if !delivered {
                        cancelled = true;
                        break;
                    }
                }
            }
        }
    }

    endpoint.cancel_all();
    while endpoint.pending() > 0 { let _ = endpoint.next_complete().await; }
    if let Some(error) = failure {
        tokio::select! { _ = &mut cancel_fut => {}, _ = block_tx.send(Err(error)) => {} }
    } else if !cancelled && !words.is_empty() {
        let samples = words.len() as u64 * DSLOGIC_ATOMIC_SAMPLES;
        tokio::select! { _ = &mut cancel_fut => {}, _ = block_tx.send(Ok(Block { words, samples })) => {} }
    }
}

// 必须消费完整的设备触发头。否则残留的 512 字节会伪装成电平样本，
// 造成假跳变并让后续采样序号偏移；长度或标识不符时停止采集。
fn validate_trigger_header(header: &[u8]) -> Result<(), String> {
    if header.len() != TRIGGER_HEADER_BYTES {
        return Err(format!(
            "Invalid U3Pro16 trigger header length {}, expected {TRIGGER_HEADER_BYTES}; reconnect DSLogic",
            header.len()
        ));
    }
    let check_id = u32::from_le_bytes(header[..4].try_into().unwrap());
    if check_id != TRIG_CHECKID {
        return Err(format!(
            "Invalid trigger header {check_id:#010x}, expected {TRIG_CHECKID:#010x}; reconnect DSLogic"
        ));
    }
    Ok(())
}

// USB completion boundaries need not coincide with 8-byte logic words.
// Retain an incomplete word instead of silently dropping its bytes.
#[derive(Default)]
struct WordAssembler { tail: [u8; 8], used: usize }
impl WordAssembler {
    fn append(&mut self, mut data: &[u8], words: &mut Vec<u64>) {
        if self.used > 0 {
            let n = (8 - self.used).min(data.len());
            self.tail[self.used..self.used + n].copy_from_slice(&data[..n]);
            self.used += n; data = &data[n..];
            if self.used == 8 { words.push(u64::from_le_bytes(self.tail)); self.used = 0; }
        }
        let mut chunks = data.chunks_exact(8);
        for chunk in &mut chunks { words.push(u64::from_le_bytes(chunk.try_into().unwrap())); }
        let remainder = chunks.remainder();
        if !remainder.is_empty() {
            self.tail[..remainder.len()].copy_from_slice(remainder); self.used = remainder.len();
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn u3pro16_requires_the_whole_1024_byte_trigger_header() {
        let mut header = vec![0; 1024];
        header[..4].copy_from_slice(&TRIG_CHECKID.to_le_bytes());
        assert!(validate_trigger_header(&header).is_ok());
        // USB2 packet alignment is not this device's trigger-header size.
        assert!(validate_trigger_header(&header[..512]).is_err());
        assert!(validate_trigger_header(&header[..3]).is_err());
        header.push(0);
        assert!(validate_trigger_header(&header).is_err());
    }
    #[test]
    fn invalid_trigger_id_never_becomes_sample_data() {
        let header = vec![0xff; 1024];
        assert!(validate_trigger_header(&header).is_err());
    }
    #[test]
    fn arbitrary_usb_boundaries_preserve_all_sample_bits() {
        let input: Vec<u8> = (0..=255).collect();
        for size in 1..35 {
            let mut assembler = WordAssembler::default(); let mut words = Vec::new();
            for chunk in input.chunks(size) { assembler.append(chunk, &mut words); }
            let bytes: Vec<u8> = words.into_iter().flat_map(u64::to_le_bytes).collect();
            assert_eq!(input, bytes); assert_eq!(assembler.used, 0);
        }
    }
}
