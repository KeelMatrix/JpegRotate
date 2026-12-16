using KeelMatrix.JpegRotate;

var bytes = File.ReadAllBytes("aligned.jpg");
var result = JpegRotator.Rotate(bytes, JpegRotation.Clockwise90);
using var output = new FileStream("rotated.jpg", FileMode.CreateNew);
output.Write(result.Data);
Console.WriteLine($"{result.Width}x{result.Height}");
