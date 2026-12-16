"""Generate the test-only synthetic RGB profile with Little CMS 2."""
import ctypes
import ctypes.util
from pathlib import Path

lcms = ctypes.CDLL(ctypes.util.find_library("lcms2"))
lcms.cmsCreate_sRGBProfile.restype = ctypes.c_void_p
lcms.cmsSaveProfileToMem.argtypes = (ctypes.c_void_p, ctypes.c_void_p, ctypes.POINTER(ctypes.c_uint32))
lcms.cmsCloseProfile.argtypes = (ctypes.c_void_p,)

profile = lcms.cmsCreate_sRGBProfile()
if not profile:
    raise RuntimeError("Little CMS could not create an sRGB profile")
try:
    size = ctypes.c_uint32()
    if not lcms.cmsSaveProfileToMem(profile, None, ctypes.byref(size)):
        raise RuntimeError("Little CMS could not determine the profile size")
    buffer = ctypes.create_string_buffer(size.value)
    if not lcms.cmsSaveProfileToMem(profile, buffer, ctypes.byref(size)):
        raise RuntimeError("Little CMS could not serialize the profile")
    result = bytearray(buffer.raw)
    # ICC creation date, big-endian year, month, day, hour, minute, second.
    result[24:36] = bytes.fromhex("07EA00010001000000000000")
    (Path(__file__).parent / "Fixtures" / "synthetic-srgb.icc").write_bytes(result)
finally:
    lcms.cmsCloseProfile(profile)
