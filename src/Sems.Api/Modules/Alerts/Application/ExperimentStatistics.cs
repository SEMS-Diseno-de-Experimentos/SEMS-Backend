namespace Sems.Api.Modules.Alerts.Application;

/// <summary>
/// Estadistica del analisis de los experimentos (secciones 8.2.5 y 8.4.1).
/// </summary>
/// <remarks>
/// <para>Se calcula aqui y no en una hoja de calculo para que el resultado que
/// se presenta sea exactamente el de los datos, sin pasos a mano entre medio.
/// Los mismos episodios se pueden exportar en CSV para verificarlo fuera.</para>
///
/// <para>Las formulas son las clasicas para proporciones con muestras chicas:
/// Wilson para el intervalo de cada brazo (el de Wald se sale de [0, 1] con
/// pocos casos), Newcombe para la diferencia, y Fisher exacto ademas de la
/// prueba z, porque con 17 a 29 episodios por grupo la aproximacion normal
/// todavia no es de fiar.</para>
/// </remarks>
public static class ExperimentStatistics
{
    public const double Z95 = 1.959963984540054;
    public const double Z80 = 0.8416212335729143;

    /// <summary>Intervalo de Wilson al 95 % para k exitos en n.</summary>
    public static (double Low, double High) Wilson(int k, int n, double z = Z95)
    {
        if (n == 0)
        {
            return (0, 1);
        }
        var p = (double)k / n;
        var z2 = z * z;
        var centro = (p + z2 / (2 * n)) / (1 + z2 / n);
        var radio = z * Math.Sqrt(p * (1 - p) / n + z2 / (4.0 * n * n)) / (1 + z2 / n);
        return (Math.Max(0, centro - radio), Math.Min(1, centro + radio));
    }

    /// <summary>
    /// Diferencia p1 - p2 con su intervalo al 95 % por el metodo 10 de Newcombe
    /// (1998), que combina los intervalos de Wilson de cada grupo.
    /// </summary>
    public static (double Diff, double Low, double High) Difference(int k1, int n1, int k2, int n2)
    {
        if (n1 == 0 || n2 == 0)
        {
            return (0, -1, 1);
        }
        var p1 = (double)k1 / n1;
        var p2 = (double)k2 / n2;
        var (l1, u1) = Wilson(k1, n1);
        var (l2, u2) = Wilson(k2, n2);
        var d = p1 - p2;
        var bajo = d - Math.Sqrt(Math.Pow(p1 - l1, 2) + Math.Pow(u2 - p2, 2));
        var alto = d + Math.Sqrt(Math.Pow(u1 - p1, 2) + Math.Pow(p2 - l2, 2));
        return (d, Math.Max(-1, bajo), Math.Min(1, alto));
    }

    /// <summary>Prueba z de dos proporciones con varianza combinada, a dos colas.</summary>
    public static (double Z, double P) TwoProportionZ(int k1, int n1, int k2, int n2)
    {
        if (n1 == 0 || n2 == 0)
        {
            return (0, 1);
        }
        var p = (double)(k1 + k2) / (n1 + n2);
        var se = Math.Sqrt(p * (1 - p) * (1.0 / n1 + 1.0 / n2));
        if (se == 0)
        {
            return (0, 1);
        }
        var z = ((double)k1 / n1 - (double)k2 / n2) / se;
        return (z, 2 * (1 - NormalCdf(Math.Abs(z))));
    }

    /// <summary>
    /// Prueba exacta de Fisher a dos colas: suma las tablas con margenes fijos
    /// tan o menos probables que la observada.
    /// </summary>
    public static double FisherExact(int k1, int n1, int k2, int n2)
    {
        if (n1 == 0 || n2 == 0)
        {
            return 1;
        }
        var exitos = k1 + k2;
        var total = n1 + n2;
        var minimo = Math.Max(0, exitos - n2);
        var maximo = Math.Min(exitos, n1);

        double LogProb(int a) =>
            LogComb(n1, a) + LogComb(n2, exitos - a) - LogComb(total, exitos);

        var observada = LogProb(k1);
        double p = 0;
        for (var a = minimo; a <= maximo; a++)
        {
            var lp = LogProb(a);
            // Tolerancia relativa para no dejar fuera tablas de igual
            // probabilidad por error de redondeo.
            if (lp <= observada + 1e-7)
            {
                p += Math.Exp(lp);
            }
        }
        return Math.Min(1, p);
    }

    /// <summary>
    /// Tamano por grupo para detectar p1 frente a p2 (formula de la seccion
    /// 8.2.5), con alfa 0.05 a dos colas y potencia 0.80.
    /// </summary>
    public static int RequiredPerGroup(double p1, double p2, double zAlfa = Z95, double zBeta = Z80)
    {
        var media = (p1 + p2) / 2;
        var a = zAlfa * Math.Sqrt(2 * media * (1 - media));
        var b = zBeta * Math.Sqrt(p1 * (1 - p1) + p2 * (1 - p2));
        return (int)Math.Ceiling(Math.Pow(a + b, 2) / Math.Pow(p1 - p2, 2));
    }

    /// <summary>
    /// Correlacion intraclase por ANOVA para una respuesta binaria agrupada
    /// por local, y el efecto de diseno que de ella resulta.
    /// </summary>
    /// <remarks>
    /// Los episodios de un mismo local se parecen entre si: tratarlos como
    /// independientes infla la significancia (seccion 8.2.3). Con menos de dos
    /// locales no hay variacion entre grupos que medir y se devuelve null.
    /// </remarks>
    public static (double? Icc, double MeanClusterSize, double DesignEffect) Clustering(
        IReadOnlyList<(int Exitos, int Total)> grupos)
    {
        var conDatos = grupos.Where(g => g.Total > 0).ToList();
        var n = conDatos.Sum(g => g.Total);
        var k = conDatos.Count;
        if (k == 0)
        {
            return (null, 0, 1);
        }
        var m = (double)n / k;
        if (k < 2 || n <= k)
        {
            return (null, m, 1);
        }

        var pGlobal = (double)conDatos.Sum(g => g.Exitos) / n;
        var ssEntre = conDatos.Sum(g => g.Total * Math.Pow((double)g.Exitos / g.Total - pGlobal, 2));
        var ssDentro = conDatos.Sum(g => g.Exitos * (1 - (double)g.Exitos / g.Total));
        var msEntre = ssEntre / (k - 1);
        var msDentro = ssDentro / (n - k);
        var m0 = (n - conDatos.Sum(g => (double)g.Total * g.Total) / n) / (k - 1);

        var denominador = msEntre + (m0 - 1) * msDentro;
        double icc = denominador <= 0 ? 0 : (msEntre - msDentro) / denominador;
        icc = Math.Clamp(icc, 0, 1);
        return (icc, m, 1 + (m - 1) * icc);
    }

    public static double NormalCdf(double x) => 0.5 * (1 + Erf(x / Math.Sqrt(2)));

    /// <summary>Funcion de error, aproximacion 7.1.26 de Abramowitz y Stegun.</summary>
    private static double Erf(double x)
    {
        var signo = Math.Sign(x);
        x = Math.Abs(x);
        var t = 1 / (1 + 0.3275911 * x);
        var y = 1 - ((((1.061405429 * t - 1.453152027) * t + 1.421413741) * t - 0.284496736) * t
                     + 0.254829592) * t * Math.Exp(-x * x);
        return signo * y;
    }

    private static double LogComb(int n, int k) => LogFactorial(n) - LogFactorial(k) - LogFactorial(n - k);

    private static double LogFactorial(int n)
    {
        double s = 0;
        for (var i = 2; i <= n; i++)
        {
            s += Math.Log(i);
        }
        return s;
    }
}
