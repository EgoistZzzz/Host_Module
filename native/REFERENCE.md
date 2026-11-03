# USB transport reference

Source supplied by the user: the `dsview-cap-rs` transport module of `motor-data-analyzer`.
Read/copy date: 2026-10-29. The original directory was not modified. Task-level SHA256 snapshots are kept in the delivery evidence directory.

Device-control procedures were also referenced from [DreamSourceLab/DSView](https://github.com/DreamSourceLab/DSView), a separate upstream project. See `../THIRD_PARTY_NOTICES.md` for the distinction and license status.

`dslogic-usb` contains the reference transport's arm setting layout, constants, USB register/control format, device checks, and asynchronous queued bulk capture. It does not contain the motor analyzer GUI, Manchester decoder, SWO decoder, ITM schema, or motor-control code.

Local changes:

- Return transport errors rather than continuing a discontinuous stream.
- Reject an invalid first trigger header.
- Preserve incomplete 8-byte sample words between USB completions.
- Bound the downstream block queue to 32 and allow cancellation while it is full.
- Add a finite wait for FPGA clear and expose overflow status.
- Explicitly set USB2 GPIF WORDWIDE, following the DSView `dsl_fpga_arm` procedure: https://github.com/DreamSourceLab/DSView/blob/master/libsigrok4DSL/hardware/DSL/dsl.c .
- Add a bridge executable with binary-only stdout, stop-on-stdin/EOF, status/error stderr, bounded capture budget, and guaranteed normal stop after capture-loop errors.

Dependencies `nusb = 0.2.3` and `tokio = 1.52.3` match the reference project's version family and are locked in Cargo.lock. UART/PCUR decoding is implemented in the existing C# Host. The reference project's SWO encoding does not match this firmware's UART packets.

The supplied reference did not include a standalone LICENSE/COPYING file or a Cargo license declaration. This note records provenance; it does not grant a license. See `../THIRD_PARTY_NOTICES.md` for publication status.
