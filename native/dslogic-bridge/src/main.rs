//! Host internal transport only. stdout is binary; all messages go to stderr.
//! The MCU continues its existing UART/PCUR transmission; no target writes.
use dsview_cap_rs::{DslogicConfig, VTH_VOLTAGE, open_device, start_capture};
use std::io::{BufWriter, Write};

#[tokio::main]
async fn main() {
    if let Err(e) = run().await {
        eprintln!("ERROR: {e}");
        std::process::exit(1);
    }
}

async fn run() -> Result<(), String> {
    let args: Vec<String> = std::env::args().skip(1).collect();
    if args.as_slice() == ["--list"] {
        let mut count = 0;
        for d in nusb::list_devices().await.map_err(|e| e.to_string())? {
            if d.vendor_id() == 0x2a0e && d.product_id() == 0x002a {
                println!("DSLogic U3Pro16 | {:?} | {}", d.speed(), d.product_string().unwrap_or(""));
                count += 1;
            }
        }
        println!("devices={count}");
        return Ok(());
    }
    if args.len() != 4 || args[0] != "--channel" || args[2] != "--samplerate" {
        return Err("Usage: DSLogicBridge --channel 0..15 --samplerate 100000000|250000000|500000000, or --list".into());
    }
    let channel: u8 = args[1].parse().map_err(|_| "Invalid channel")?;
    let sample_rate: u64 = args[3].parse().map_err(|_| "Invalid samplerate")?;
    if channel > 15 || ![100_000_000, 250_000_000, 500_000_000].contains(&sample_rate) {
        return Err("Unsupported channel or samplerate".into());
    }

    // A dedicated stdin thread keeps the capture loop cancellable. EOF also stops
    // capture when its parent is closed; no console window or Ctrl-C is needed.
    let (stop_tx, mut stop_rx) = tokio::sync::oneshot::channel();
    std::thread::spawn(move || {
        let mut line = String::new();
        let _ = std::io::stdin().read_line(&mut line);
        let _ = stop_tx.send(());
    });
    let dev = open_device().await?;
    let usb3 = dev.is_usb3();
    eprintln!("USB {} | threshold {VTH_VOLTAGE} V | D{channel} | {sample_rate} samples/s", if usb3 { "SuperSpeed" } else { "HighSpeed" });
    let mut capture = start_capture(dev, DslogicConfig { channel, sample_rate, limit_samples: 0 }).await?;
    let mut output = BufWriter::with_capacity(256 * 1024, std::io::stdout());
    let result = async {
        // DSLP v1: magic, uint32 version, uint64 Hz, uint32 channel, uint32 flags.
        output.write_all(b"DSLP").map_err(|e| e.to_string())?;
        output.write_all(&1u32.to_le_bytes()).map_err(|e| e.to_string())?;
        output.write_all(&sample_rate.to_le_bytes()).map_err(|e| e.to_string())?;
        output.write_all(&(channel as u32).to_le_bytes()).map_err(|e| e.to_string())?;
        output.write_all(&(usb3 as u32).to_le_bytes()).map_err(|e| e.to_string())?;
        output.flush().map_err(|e| e.to_string())?;
        let mut status_tick = tokio::time::interval(std::time::Duration::from_secs(1));
        let max_actual = ((u32::MAX as u64) << 4) & !1023u64;
        let capture_seconds = (sample_rate * 600).min(max_actual) as f64 / sample_rate as f64;
        let capture_started = std::time::Instant::now();
        loop {
            tokio::select! {
                _ = &mut stop_rx => break,
                _ = status_tick.tick() => {
                    if capture_started.elapsed().as_secs_f64() >= capture_seconds {
                        eprintln!("CAPTURE_LIMIT: initial mode reached its finite capture budget; reconnect to continue");
                        break;
                    }
                    capture.check_overflow().await?;
                },
                block = capture.recv_block() => {
                    let Some(block) = block else { return Err("USB capture ended (sample limit or disconnected); reconnect to start a new capture".into()); };
                    let block = block?;
                    let length = u32::try_from(block.words.len() * 8).map_err(|e| e.to_string())?;
                    let samples = u32::try_from(block.samples).map_err(|e| e.to_string())?;
                    // Every word carries 64 consecutive samples, bit 0 first.
                    output.write_all(&length.to_le_bytes()).map_err(|e| e.to_string())?;
                    output.write_all(&samples.to_le_bytes()).map_err(|e| e.to_string())?;
                    for word in block.words { output.write_all(&word.to_le_bytes()).map_err(|e| e.to_string())?; }
                    output.flush().map_err(|e| e.to_string())?;
                }
            }
        }
        Ok::<(), String>(())
    }.await;
    // Always stop the FPGA, cancel/drain transfers, and halt GPIF, even on pipe errors.
    capture.stop().await;
    result
}
