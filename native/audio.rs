#![no_std]
// One call per interleaved stereo block. No allocation, I/O or retained pointers.
use core::{panic::PanicInfo, slice};

#[panic_handler]
fn abort(_: &PanicInfo) -> ! {
    // All indices below are checked before entering the loop.
    unsafe { core::arch::asm!("ud2", options(noreturn, nostack)); }
}

#[no_mangle]
pub static _fltused: i32 = 0;

// The .NET caller pins three non-overlapping buffers for this call only.
// Lengths for input and output are in f32 elements, not stereo frames.
#[no_mangle]
pub unsafe extern "C" fn island_render_v1(
    input: *const f32, input_len: i32, output: *mut f32, output_len: i32,
    start: i32, frames: i32, correction: i32, goal: f32, gain: *mut f32,
) -> f32 {
    if input.is_null() || output.is_null() || gain.is_null()
        || input_len < 2 || input_len > 768000 || input_len % 2 != 0
        || start < 0 || start >= input_len/2 || frames < 1 || frames > input_len/2
        || output_len < frames * 2 || !(-1..=1).contains(&correction)
        || !(0.0..=1.0).contains(&goal) || !(0.0..=1.0).contains(&*gain)
    {return -1.0;}
    let ring = slice::from_raw_parts(input, input_len as usize);
    let dst = slice::from_raw_parts_mut(output, frames as usize * 2);
    let mut g = *gain;
    let mut peak = 0.0_f32;
    let mut pos = start as usize * 2;
    for (j,pair) in dst.chunks_exact_mut(2).enumerate() {
        g += (goal - g).clamp(-0.001, 0.001);
        let mut left = ring[pos] * g;
        let mut right = ring[pos+1] * g;
        if correction != 0 {
            let neighbor = if correction > 0 {
                if pos+2 == ring.len() {0} else {pos+2}
            } else if pos == 0 {ring.len()-2} else {pos-2};
            let t = j as f32 / frames as f32;
            left += (ring[neighbor]*g - left)*t;
            right += (ring[neighbor+1]*g - right)*t;
        }
        if !left.is_finite() {left = 0.0;}
        if !right.is_finite() {right = 0.0;}
        peak = peak.max(left.abs()).max(right.abs());
        pair[0] = left.clamp(-1.0,1.0);
        pair[1] = right.clamp(-1.0,1.0);
        pos += 2;
        if pos == ring.len() {pos=0;}
    }
    *gain = g;
    peak
}
