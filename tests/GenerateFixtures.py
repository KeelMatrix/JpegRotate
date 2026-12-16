"""Generate deterministic synthetic JPEGs using libjpeg-turbo 3.2.1."""
import argparse
from pathlib import Path
import random
import subprocess
import tempfile


def encode(cjpeg, target, width, height, sampling, progressive, seed, quantizers, quality=95):
    pixels = random.Random(seed).randbytes(width * height * 3)
    ppm = f"P6\n{width} {height}\n255\n".encode() + pixels
    args = [cjpeg, "-sample", f"{sampling},1x1,1x1", "-optimize"]
    if quantizers:
        args += ["-qtables", str(quantizers), "-qslots", "0,1,2"]
    else:
        args += ["-quality", str(quality)]
    if progressive:
        args += ["-progressive"]
    target.write_bytes(subprocess.run(args, input=ppm, stdout=subprocess.PIPE, check=True).stdout)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("cjpeg")
    parser.add_argument("jpegtran")
    parser.add_argument("--workloads", type=Path)
    args = parser.parse_args()
    for executable in (args.cjpeg, args.jpegtran):
        version = subprocess.run([executable, "-version"], capture_output=True, check=True)
        if b"libjpeg-turbo version 3.2.1 " not in version.stdout + version.stderr:
            raise SystemExit("Expected libjpeg-turbo 3.2.1")

    if args.workloads:
        args.workloads.mkdir(parents=True, exist_ok=True)
        encode(args.cjpeg, args.workloads / "noisy444.jpg", 4096, 4096, "1x1", False, 3411, None, quality=93)
        encode(args.cjpeg, args.workloads / "progressive420.jpg", 2048, 2048, "2x2", True, 3448, None, quality=93)
        return

    root = Path(__file__).resolve().parent.parent
    fixtures = root / "tests" / "Fixtures"
    fixtures.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory() as scratch:
        quantizers = Path(scratch) / "quantizers.txt"
        quantizers.write_text("\n".join(" ".join(str(1 + (i * 7 + j * 19) % 63)
                                               for i in range(64)) for j in range(3)))
        for index, (name, sampling) in enumerate(
                (("444", "1x1"), ("422h", "2x1"), ("422v", "1x2"), ("420", "2x2"))):
            for mode in ("baseline", "progressive"):
                source = fixtures / f"{name}-{mode}.jpg"
                encode(args.cjpeg, source, 32, 48, sampling, mode == "progressive", 3405 + index, quantizers)
                for angle in (90, 180, 270):
                    output = fixtures / f"{source.stem}-{angle}.jpg"
                    subprocess.run([args.jpegtran, "-copy", "none", "-perfect", "-optimize",
                                    "-rotate", str(angle), "-outfile", str(output), str(source)], check=True)
        encode(args.cjpeg, root / "samples" / "Rotate" / "aligned.jpg",
               32, 48, "2x2", False, 3405, None)
        subprocess.run([args.jpegtran, "-copy", "none", "-optimize", "-restart", "3B",
                        "-outfile", str(fixtures / "420-restarts.jpg"),
                        str(fixtures / "420-baseline.jpg")], check=True)


if __name__ == "__main__":
    main()
