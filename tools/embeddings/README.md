# Embeddings model (optional)

Place ONNX MiniLM here as `model.onnx` (all-MiniLM-L6-v2, dim 384).

If the file is missing, `/v1/embeddings` uses a deterministic hash (same dim) so tests and mock hosts keep working.

Download example:

```
huggingface-cli download sentence-transformers/all-MiniLM-L6-v2 onnx/model.onnx --local-dir .
```
