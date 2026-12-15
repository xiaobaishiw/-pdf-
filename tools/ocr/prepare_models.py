"""Reproduce the offline PP-OCRv6 assets. Only needed when updating the models.

Pass a folder containing Paddle's two official *_onnx_infer.tar files and
ppocrv6_dict.txt. Build tools only: onnx 1.23.2 and numpy. No network access.
See src/InkboardPdfStudio/Models/Ocr/README.md for the upstream sources.
"""
import hashlib
import sys
import tarfile
from pathlib import Path

import numpy as np
import onnx
from onnx import TensorProto, helper, numpy_helper


def read_model(folder, variant, expected):
    stem = "PP-OCRv6_" + variant + "_onnx_infer"
    with tarfile.open(folder / (stem + ".tar"), "r") as archive:
        data = archive.extractfile(stem + "/inference.onnx").read()
    check(data, expected)
    return data


def check(data, expected):
    if hashlib.sha256(data).hexdigest() != expected:
        raise ValueError("Unexpected upstream model or vocabulary, check the source.")


def pack_recognizer(data):
    # Per-output-channel weight storage. Constant-foldable Cast + Mul works
    # in the original opset 11 and leaves all activations at float precision.
    model = onnx.load_from_string(data)
    graph = model.graph
    new_weights = []
    restore = []
    for w in graph.initializer:
        if (w.data_type != TensorProto.FLOAT or len(w.dims) not in (2, 4)
                or np.prod(w.dims) < 1024 or ".w_" not in w.name):
            new_weights.append(w)
            continue
        a = numpy_helper.to_array(w)
        axes = (0,) if a.ndim == 2 else (1, 2, 3)
        scale = np.maximum(np.abs(a).max(axis=axes, keepdims=True) / np.float32(127), np.float32(1e-10))
        q = np.rint(a / scale).clip(-127, 127).astype(np.int8)
        n = w.name
        new_weights += [numpy_helper.from_array(q, n + ".i8"), numpy_helper.from_array(scale, n + ".scale")]
        restore += [helper.make_node("Cast", [n + ".i8"], [n + ".f"], to=TensorProto.FLOAT),
                    helper.make_node("Mul", [n + ".f", n + ".scale"], [n])]
    del graph.initializer[:]
    graph.initializer.extend(new_weights)
    nodes = list(graph.node)
    del graph.node[:]
    graph.node.extend(restore + nodes)
    onnx.checker.check_model(model)
    return model.SerializeToString()


def main():
    src = Path(sys.argv[1])
    output = Path(__file__).resolve().parents[2] / "src/InkboardPdfStudio/Models/Ocr"
    det = read_model(src, "tiny_det", "193bab7a04fca699a6c82e6abb5b81bdb28177f0abd4062552b04908dafb19f8")
    rec = read_model(src, "small_rec", "5435fd747c9e0efe15a96d0b378d5bd157e9492ed8fd80edf08f30d02fa24634")
    vocab = (src / "ppocrv6_dict.txt").read_bytes()
    check(vocab, "b5f2bfe2bdd9448429e3e82b51c789775d9b42f2403d082b00662eb77e401c5d")
    output.mkdir(parents=True, exist_ok=True)
    for name, data in [("detect.onnx", det), ("recognize.onnx", pack_recognizer(rec)), ("characters.keys", vocab)]:
        (output / name).write_bytes(data)
        print(name, len(data), hashlib.sha256(data).hexdigest())


if __name__ == "__main__":
    main()
