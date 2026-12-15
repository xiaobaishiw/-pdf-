# Local OCR assets

The Windows client runs the two PP-OCRv6 networks locally on CPU with ONNX Runtime.
Models and vocabulary are packaged beside the program. There is no runtime model
download. The model data is licensed under Apache-2.0 by the PaddlePaddle Authors.

| Local file | Upstream | SHA-256 of the shipped file |
| --- | --- | --- |
| detect.onnx | [Original Tiny detector](https://paddle-model-ecology.bj.bcebos.com/paddlex/official_inference_model/paddle3.0.0/PP-OCRv6_tiny_det_onnx_infer.tar) | 193bab7a04fca699a6c82e6abb5b81bdb28177f0abd4062552b04908dafb19f8 |
| recognize.onnx | [Small recognizer](https://paddle-model-ecology.bj.bcebos.com/paddlex/official_inference_model/paddle3.0.0/PP-OCRv6_small_rec_onnx_infer.tar) | 2fe93d0398b42784a58db93b9f5644e79f358795d7808c4aa4f7fd8d1815cd25 |
| characters.keys | [Small vocabulary](https://raw.githubusercontent.com/PaddlePaddle/PaddleOCR/main/ppocr/utils/dict/ppocrv6_dict.txt) | b5f2bfe2bdd9448429e3e82b51c789775d9b42f2403d082b00662eb77e401c5d |

Inkboard uses the 18,708-entry vocabulary to preserve characters such as 別、資、擊、頁、儲.
The recognizer stores large weights as signed 8-bit values with per-channel scales.
The graph restores float weights for inference. The detector is unmodified.

To regenerate, put the three upstream files in the same directory and run
`py -3 tools/ocr/prepare_models.py <directory>` from the repository root using
ONNX 1.23.2 and NumPy. The conversion script verifies input checksums before writing.
Building, installing and using the app requires no Python.

The PDF search layer uses an Inkboard-only font generated from this vocabulary.
It supplies metrics and Unicode mapping. Each glyph contains a closed two-point
contour with zero area and non-empty bounds so that PDFium can find and select
the invisible text. The export uses PDF text mode 3. Visible edits use normal fonts.
Run `py -3 tools/ocr/build_search_font.py` with fontTools 4.66.1 to regenerate
`InkboardSearch.ttf`. Its SHA-256 is
`5ec7478327d2c6ce3b4e9c7bcebe8852f500536f650c462f7f8359dea7d8607d`.
