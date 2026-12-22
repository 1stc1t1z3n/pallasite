namespace Pallasite.Core.Utils;

public static class MathUtils
{
    public static double Distance(int x1, int y1, int x2, int y2)
    {
        // double: the squares of a whole map do not fit an int, and NaN is neither near nor far
        var a = (double)x1 - x2;
        var b = (double)y1 - y2;

        return Math.Sqrt(a * a + b * b);
    }

    /// <summary>
    /// The original's approximate distance: 246/256 of the longer axis plus 102/256 of the shorter, in integers. Up to 4 %
    /// off the real distance (longer on the axes and at 45 degrees, shorter at about 22.5); the original's limits
    /// are measured with it, so a check that must accept what the original accepted uses it too.
    /// </summary>
    public static long DistanceApprox(long dx, long dy)
    {
        dx = Math.Abs(dx);
        dy = Math.Abs(dy);
        var (max, min) = dx < dy ? (dy, dx) : (dx, dy);
        return (max * 246 + min * 102) >> 8;
    }

    /// <summary>
    /// Returns the rotation in degrees; 0 for no direction (both 0), which would otherwise be NaN: two entities on the same
    /// point give it, and a NaN facing fails every comparison made with it later (the ambush's angle)
    /// </summary>
    public static double Rotation(double x, double y)
    {
        if (x == 0 && y == 0) return 0;
        var vectorLength = Math.Sqrt(x * x + y * y);

        var normalizedX = x / vectorLength;
        var normalizedY = y / vectorLength;
        var upVectorX = 0;
        var upVectorY = 1;

        var rotationRadians = -(Math.Atan2(normalizedY, normalizedX) - Math.Atan2(upVectorY, upVectorX));

        var rotationDegress = rotationRadians * (180 / Math.PI);
        if (rotationDegress < 0) rotationDegress += 360;
        return rotationDegress;
    }

    public static int MinMax(int min, int value, int max)
    {
        var temp = (min > value ? min : value);
        return (max < temp) ? max : temp;
    }

    public static (double X, double Y) GetDeltaByDegree(double degree)
    {
        var radian = DegreeToRadian(degree);

        var x = Math.Sin(radian);
        var y = Math.Cos(radian);
        return (x, y);
    }

    public static double DegreeToRadian(double degree)
    {
        return degree * Math.PI / 180.0;
    }
}
