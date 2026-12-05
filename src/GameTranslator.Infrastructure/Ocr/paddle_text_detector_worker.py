import argparse
import json
import math
import os
import sys
import time
from pathlib import Path


SCRIPT_DIRECTORY = Path(__file__).resolve().parent
os.environ.setdefault("PADDLE_PDX_CACHE_HOME", str(SCRIPT_DIRECTORY / "paddlex-cache"))
os.environ.setdefault("PADDLE_PDX_DISABLE_MODEL_SOURCE_CHECK", "True")
MODEL_DIRECTORY = (
    Path(os.environ["PADDLE_PDX_CACHE_HOME"])
    / "official_models"
    / "PP-OCRv6_medium_det"
)


def to_bounds(points):
    if hasattr(points, "tolist"):
        points = points.tolist()
    if not points:
        return None

    normalized = []
    for point in points:
        if hasattr(point, "tolist"):
            point = point.tolist()
        if not isinstance(point, (list, tuple)) or len(point) < 2:
            continue
        normalized.append((float(point[0]), float(point[1])))
    if not normalized:
        return None

    left = math.floor(min(point[0] for point in normalized))
    top = math.floor(min(point[1] for point in normalized))
    right = math.ceil(max(point[0] for point in normalized))
    bottom = math.ceil(max(point[1] for point in normalized))
    if right <= left or bottom <= top:
        return None
    return {"x": left, "y": top, "width": right - left, "height": bottom - top}


def write_message(payload):
    print(json.dumps(payload, separators=(",", ":")), flush=True)


class DirectPaddleTextDetector:
    """Runs the bundled PP-OCR detector without high-level PaddleOCR startup."""

    def __init__(self, timings=False, progress=False):
        init_started = time.perf_counter()
        def starting(stage):
            if timings or progress:
                write_message({"status": "startup-progress", "stage": stage})

        starting("import-cv2")
        import cv2
        starting("import-numpy")
        import numpy as np
        starting("import-paddle")
        verify_cuda_driver()
        import paddle
        if not paddle.device.is_compiled_with_cuda() or paddle.device.cuda.device_count() < 1:
            raise CudaUnavailableError()
        starting("import-paddlex")
        from paddlex.inference.models.text_detection.processors import (
            DBPostProcess,
            DetResizeForTest,
            NormalizeImage,
        )

        imports_done = time.perf_counter()
        starting("configure-model")
        model_file = MODEL_DIRECTORY / "inference.json"
        parameters_file = MODEL_DIRECTORY / "inference.pdiparams"
        if not model_file.is_file() or not parameters_file.is_file():
            raise ModelUnavailableError()

        config = paddle.inference.Config(str(model_file), str(parameters_file))
        config.disable_glog_info()
        config.enable_use_gpu(1024, 0)
        config.switch_ir_optim(True)

        self.cv2 = cv2
        self.np = np
        predictor_started = time.perf_counter()
        starting("create-predictor")
        self.predictor = paddle.inference.create_predictor(config)
        predictor_done = time.perf_counter()
        starting("configure-processors")
        self.input_handle = self.predictor.get_input_handle(
            self.predictor.get_input_names()[0]
        )
        self.output_handle = self.predictor.get_output_handle(
            self.predictor.get_output_names()[0]
        )
        self.resize = DetResizeForTest(limit_side_len=1216, limit_type="max")
        self.normalize = NormalizeImage(order="hwc")
        self.postprocess = DBPostProcess(
            thresh=0.3,
            box_thresh=0.6,
            unclip_ratio=1.2,
            max_candidates=3000,
            box_type="quad",
        )

        self.startup_timing = {"importsMs": (imports_done-init_started)*1000, "predictorMs": (predictor_done-predictor_started)*1000, "totalMs": (time.perf_counter()-init_started)*1000}

    def read_shared_bgra(self, frame):
        from multiprocessing.shared_memory import SharedMemory

        width, height = frame["width"], frame["height"]
        if width <= 0 or height <= 0:
            raise FrameDecodeError()
        block = SharedMemory(name=frame["name"], create=False)
        try:
            if width * height * 4 > block.size:
                raise FrameDecodeError()
            pixels = self.np.ndarray((height, width, 4), dtype=self.np.uint8, buffer=block.buf)
            return self.cv2.cvtColor(pixels, self.cv2.COLOR_BGRA2BGR)
        finally:
            block.close()

    def detect(self, source, threshold, box_threshold, unclip_ratio):
        started = time.perf_counter()
        threshold = float(threshold)
        box_threshold = float(box_threshold)
        unclip_ratio = float(unclip_ratio)
        if not math.isfinite(threshold) or not 0.0 < threshold <= 1.0:
            raise ValueError("Detector threshold must be within (0, 1].")
        if not math.isfinite(box_threshold) or not 0.0 < box_threshold <= 1.0:
            raise ValueError("Detector box threshold must be within (0, 1].")
        if not math.isfinite(unclip_ratio) or not 0.0 < unclip_ratio <= 10.0:
            raise ValueError("Detector unclip ratio must be within (0, 10].")

        if isinstance(source, dict):
            image = self.read_shared_bgra(source)
        else:
            image = self.cv2.imread(str(source), self.cv2.IMREAD_COLOR)
        if image is None:
            raise FrameDecodeError()

        decoded = time.perf_counter()
        resized_images, image_shapes = self.resize([image], 1216, "max")
        normalized_images = self.normalize(resized_images)
        tensor = self.np.expand_dims(
            self.np.transpose(normalized_images[0], (2, 0, 1)), axis=0
        ).astype(self.np.float32)
        prepared = time.perf_counter()
        self.input_handle.copy_from_cpu(tensor)
        self.predictor.run()
        output = self.output_handle.copy_to_cpu()
        inferred = time.perf_counter()
        polygons, scores = self.postprocess([output], image_shapes, threshold, box_threshold, unclip_ratio)

        candidates = []
        for polygon, score in zip(polygons[0], scores[0]):
            bounds = to_bounds(polygon)
            if bounds is None:
                continue
            bounds["confidence"] = float(score)
            candidates.append(bounds)
        self.detection_timing = {"decodeMs": (decoded-started)*1000, "prepareMs": (prepared-decoded)*1000, "inferAndTransferMs": (inferred-prepared)*1000, "postprocessMs": (time.perf_counter()-inferred)*1000, "totalMs": (time.perf_counter()-started)*1000}
        return candidates


class CudaUnavailableError(RuntimeError):
    pass


class ModelUnavailableError(RuntimeError):
    pass


class FrameDecodeError(RuntimeError):
    pass


def failure_code(error, startup=False):
    # Inspect locally, emit only fixed codes. Never return paths, model input or arbitrary messages.
    if isinstance(error, CudaUnavailableError):
        return "cuda-unavailable"
    if isinstance(error, ModelUnavailableError):
        return "model-missing"
    if isinstance(error, ModuleNotFoundError):
        return "dependency-missing"
    if isinstance(error, PermissionError):
        return "permission-denied"
    if isinstance(error, ImportError):
        return "native-library-load-failed"
    if isinstance(error, (FileNotFoundError, FrameDecodeError)):
        return "input-read-failed"
    if isinstance(error, MemoryError):
        return "memory-exhausted"
    message = str(error).lower()
    if "out of memory" in message or "resourceexhausted" in message:
        return "gpu-out-of-memory" if "cuda" in message or "gpu" in message else "memory-exhausted"
    if "cuda" in message or "cudnn" in message or "cublas" in message:
        return "gpu-execution-failed"
    return "initialization-failed" if startup else "inference-failed"


def verify_cuda_driver():
    # Driver API check before importing the large GPU runtime. No fallback to CPU.
    import ctypes
    try:
        driver = ctypes.WinDLL("nvcuda.dll")
        count = ctypes.c_int()
        if driver.cuInit(0) != 0 or driver.cuDeviceGetCount(ctypes.byref(count)) != 0 or count.value < 1:
            raise CudaUnavailableError()
    except (OSError, AttributeError) as error:
        raise CudaUnavailableError() from error


def run_worker(timings=False, progress=False):
    try:
        detector = DirectPaddleTextDetector(timings, progress)
    except Exception as error:
        write_message({"status": "startup-error", "errorCode": failure_code(error, startup=True)})
        return
    write_message({"status": "ready", "sharedBgra": True, "timing": detector.startup_timing if timings else None})
    for line in sys.stdin:
        request_id = None
        try:
            # The managed host explicitly writes UTF-8 without a BOM. Tolerate
            # known BOM spellings from legacy Windows host encodings as well;
            # JSON does not permit any of them ahead of the opening brace.
            request = json.loads(line.lstrip("\ufeffï»¿п»ї"))
            request_id = request.get("requestId")
            source = request.get("sharedFrame")
            if source is None:
                source = Path(request["inputPath"])
            candidates = detector.detect(source, request["threshold"], request["boxThreshold"], request["unclipRatio"])
            write_message({"status": "ok", "candidates": candidates, "requestId": request_id,
                           "timing": detector.detection_timing if timings else None})
        except Exception as error:
            write_message(
                {
                    "status": "error",
                    "requestId": request_id,
                    "errorCode": failure_code(error),
                    "candidates": [],
                }
            )


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--worker", action="store_true")
    parser.add_argument("--timings", action="store_true")
    parser.add_argument("--progress", action="store_true")
    arguments = parser.parse_args()
    if not arguments.worker:
        raise SystemExit("The PaddleOCR candidate detector must run in worker mode.")
    run_worker(arguments.timings, arguments.progress)


if __name__ == "__main__":
    main()
