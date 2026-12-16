# AI denoiser

`Models/denoiser.onnx`: our own lightweight NAFNet (4.55 M parameters), trained on the author's photos, then fine-tuned with SCUNet (Apache-2.0) as the teacher.
Input `image` and output `output`: float32 `[1, 3, 512, 512]`, RGB, 0..1. Opset 17, DepthToSpace in DCR mode.

Exported from the training folder with `export_onnx.py runs/finetune/best.pt --static 512`.
After replacing the model, regenerate `PhSpectre/Rendering/ai-denoise-probe.bin` (every 8th pixel, from 4,
of the CPU output for `AiDenoiser.ProbeInput()`) and raise `OnnxDenoiseEngine.ModelVersion`.
