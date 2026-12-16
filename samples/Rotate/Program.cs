using KeelMatrix.JpegRotate;

var bytes = File.ReadAllBytes("aligned.jpg");
var result = JpegRotator.Rotate(bytes, JpegRotation.Clockwise90);
File.WriteAllBytes("rotated.jpg", result.Data);
Console.WriteLine($"{result.Width}x{result.Height}");
