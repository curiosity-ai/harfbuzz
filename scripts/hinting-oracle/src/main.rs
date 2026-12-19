// Prints swash's hinted outlines (as GPUI's render_glyph_image gets them) and, optionally, Alpha masks.
// usage: hint-oracle <font> <face-index> <ppem> <gids: a,b,c or a-b, or text:abc> [--coords c1,c2,...] [--mask ox,oy] [--unhinted]
use swash::scale::{outline::Outline, Render, ScaleContext, Source, StrikeWith};
use swash::zeno::{Format, Vector, Verb};
use swash::FontRef;

fn main() {
    let args: Vec<String> = std::env::args().collect();
    let data = std::fs::read(&args[1]).unwrap();
    let index: usize = args[2].parse().unwrap();
    let ppem: f32 = args[3].parse().unwrap();
    let mut gids = Vec::new();
    let font = FontRef::from_index(&data, index).unwrap();
    if let Some(text) = args[4].strip_prefix("text:") {
        for c in text.chars() {
            let g = font.charmap().map(c);
            if !gids.contains(&g) { gids.push(g); }
        }
    } else {
    for part in args[4].split(',') {
        if let Some((a, b)) = part.split_once('-') {
            for g in a.parse::<u16>().unwrap()..=b.parse::<u16>().unwrap() { gids.push(g); }
        } else { gids.push(part.parse::<u16>().unwrap()); }
    }
    }
    let mut coords: Vec<i16> = Vec::new();
    let mut mask: Option<(f32, f32)> = None;
    let mut hint = true;
    let mut i = 5;
    while i < args.len() {
        match args[i].as_str() {
            "--coords" => { coords = args[i + 1].split(',').map(|c| c.parse().unwrap()).collect(); i += 2; }
            "--mask" => { let (x, y) = args[i + 1].split_once(',').unwrap(); mask = Some((x.parse().unwrap(), y.parse().unwrap())); i += 2; }
            "--unhinted" => { hint = false; i += 1; }
            a => panic!("unknown arg {a}"),
        }
    }
    let mut context = ScaleContext::new();
    let mut scaler = context.builder(font).size(ppem).hint(hint).normalized_coords(&coords).build();
    let mut outline = Outline::new();
    for &gid in &gids {
        if let Some((ox, oy)) = mask {
            let image = Render::new(&[Source::Bitmap(StrikeWith::ExactSize), Source::Outline])
                .format(Format::Alpha)
                .offset(Vector::new(ox, oy))
                .render(&mut scaler, gid);
            match image {
                Some(image) => {
                    let p = image.placement;
                    let hex: String = image.data.iter().map(|b| format!("{b:02x}")).collect();
                    println!("m {gid} {} {} {} {} {hex}", p.left, p.top, p.width, p.height);
                }
                None => println!("m {gid} none"),
            }
            continue;
        }
        if !scaler.scale_outline_into(gid, &mut outline) {
            println!("g {gid} none");
            continue;
        }
        let mut s = format!("g {gid}");
        let pts = outline.points();
        let mut k = 0;
        for verb in outline.verbs() {
            let n = match verb { Verb::MoveTo => { s.push_str(" M"); 1 } Verb::LineTo => { s.push_str(" L"); 1 } Verb::QuadTo => { s.push_str(" Q"); 2 } Verb::CurveTo => { s.push_str(" C"); 3 } Verb::Close => { s.push_str(" Z"); 0 } };
            for _ in 0..n { s.push_str(&format!(" {} {}", fx(pts[k].x), fx(pts[k].y))); k += 1; }
        }
        println!("{s}");
    }
}

/// A coordinate: an integer in 1/64 pixel when exact (26.6 values), otherwise the f32 in pixels (always
/// printed with a '.' or an exponent).
fn fx(v: f32) -> String {
    let s = v as f64 * 64.0;
    if s.fract() == 0.0 { format!("{}", s as i64) } else { format!("{v:?}") }
}
