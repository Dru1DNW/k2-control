using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

// Флаг на сетке 16 клавиш x 6 рядов. Цвета подобраны под светодиоды, чёрный значит «не горит».
public class Flag
{
    public string Name; public Color[,] Cells = new Color[6, 16];

    static readonly Dictionary<char, Color> Palette = new Dictionary<char, Color> {
        {'W', Colors.White}, {'R', Color.FromRgb(255, 0, 0)}, {'B', Color.FromRgb(0, 40, 255)}, {'S', Color.FromRgb(0, 170, 255)},
        {'G', Color.FromRgb(0, 200, 30)}, {'Y', Color.FromRgb(255, 190, 0)}, {'O', Color.FromRgb(255, 90, 0)}, {'M', Color.FromRgb(150, 0, 20)}, {'K', Colors.Black} };

    // «Литва =YGR» полосы сверху вниз, «Франция |BWR» полосы слева направо,
    // «Дания 5R2W9R/…» шесть рядов, число перед буквой значит «столько клавиш подряд».
    static readonly string[] Data = {
        "Грузия 7W2R7W/3WR3W2R3WR3W/16R/16R/3WR3W2R3WR3W/7W2R7W", "Беларусь W15R/16R/W15R/16R/W15G/R15G", "Украина =SY", "Казахстан Y15S/Y6S3Y6S/Y5S5Y5S/Y6S3Y6S/Y5S5Y5S/Y15S",
        "Армения =RBO", "Азербайджан 16S/16S/6R2WRW6R/6R2WRW6R/16G/16G", "Узбекистан 2SW2SW10S/16S/16W/16W/16G/16G",
        "Киргизия 16R/6R4Y6R/5R6Y5R/5R6Y5R/6R4Y6R/16R", "Молдова |BYR", "Литва =YGR", "Латвия =MWM", "Эстония =BKW",
        "Германия =KRY", "Франция |BWR", "Италия |GWR", "Испания 16R/16Y/16Y/16Y/16Y/16R", "Португалия 6G10R/6G10R/5G2Y9R/5G2Y9R/6G10R/6G10R",
        "Великобритания 2W4BW2RW4B2W/2B2W2BW2RW2B2W2B/16R/16R/2B2W2BW2RW2B2W2B/2W4BW2RW4B2W", "Ирландия |GWO", "Нидерланды =RWB", "Бельгия |KYR",
        "Швейцария 16R/7R2W7R/5R6W5R/5R6W5R/7R2W7R/16R", "Австрия =RWR", "Польша =WR", "Чехия B15W/3B13W/5B11W/5B11R/3B13R/B15R",
        "Россия =WBR", "Венгрия =RWG", "Румыния |BYR", "Болгария =WGR", "Сербия =RBW", "Греция 2BW13B/16W/2BW13B/16W/16B/16W",
        "Швеция 5B2Y9B/5B2Y9B/16Y/16Y/5B2Y9B/5B2Y9B", "Норвегия 4RW2BW8R/5W2B9W/16B/16B/5W2B9W/4RW2BW8R", "Финляндия 5W2B9W/5W2B9W/16B/16B/5W2B9W/5W2B9W", "Дания 5R2W9R/5R2W9R/16W/16W/5R2W9R/5R2W9R",
        "США BWBWBWB9R/7B9W/BWBWBWB9R/16W/16R/16W", "Канада 4R8W4R/4R3W2R3W4R/4RW6RW4R/4R2W4R2W4R/4R3W2R3W4R/4R8W4R", "Мексика 5G6W5R/5G6W5R/5G2W2O2W5R/5G2W2O2W5R/5G6W5R/5G6W5R",
        "Бразилия 16G/5G6Y5G/2G4Y4B4Y2G/2G4Y4B4Y2G/5G6Y5G/16G", "Аргентина 16S/16S/7W2Y7W/7W2Y7W/16S/16S",
        "Турция 16R/4R3W9R/3R2W4RW6R/3R2W4RW6R/4R3W9R/16R", "Израиль 16B/7W2B7W/6WB2WB6W/6WB2WB6W/7W2B7W/16B", "Индия 16O/16O/7W2B7W/7W2B7W/16G/16G",
        "Китай 16R/R3Y2RY9R/R3Y3RY8R/2RY3RY9R/16R/16R", "Япония 16W/6W4R6W/5W6R5W/5W6R5W/6W4R6W/16W", "Корея 16W/2K4W4R4W2K/5W6R5W/5W6B5W/2K4W4B4W2K/16W", "Вьетнам 16R/7R2Y7R/5R6Y5R/6R4Y6R/5R2Y2R2Y5R/16R" };

    public static readonly Flag[] All = Data.Select(Parse).ToArray();

    static Flag Parse(string line)
    {
        int space = line.IndexOf(' '); string body = line.Substring(space + 1);
        var flag = new Flag { Name = line.Substring(0, space) };
        string[] rows = null;
        if (char.IsLetterOrDigit(body[0])) rows = body.Split('/').Select(Unroll).ToArray();
        for (int r = 0; r < 6; r++)
            for (int c = 0; c < 16; c++)
            {
                string stripes = body.Substring(1);
                flag.Cells[r, c] = Palette[rows != null ? rows[r][c] : body[0] == '=' ? stripes[r * stripes.Length / 6] : stripes[c * stripes.Length / 16]];
            }
        return flag;
    }

    static string Unroll(string row)
    {
        string result = ""; int n = 0;
        foreach (char ch in row)
            if (char.IsDigit(ch)) n = n * 10 + ch - '0';
            else { result += new string(ch, n == 0 ? 1 : n); n = 0; }
        return result;
    }

    public static bool WellFormed()
    {
        return Data.All(d => { var body = d.Substring(d.IndexOf(' ') + 1); return !char.IsLetterOrDigit(body[0]) || body.Split('/').Length == 6 && body.Split('/').All(r => Unroll(r).Length == 16); });
    }

    public void Paint(byte[] leds)
    {
        foreach (var k in KeyLayout.Keys) Lighting.SetColor(leds, k.Index, Cells[k.Row, (int)k.X < 16 ? (int)k.X : 15]);
    }

    public ImageSource Picture()
    {
        var group = new DrawingGroup();
        for (int r = 0; r < 6; r++)
            for (int c = 0; c < 16; c++)
            {
                var color = Cells[r, c] == Colors.Black ? Color.FromRgb(34, 34, 38) : Cells[r, c];
                group.Children.Add(new GeometryDrawing(new SolidColorBrush(color), null, new RectangleGeometry(new Rect(c, r * 1.7, 1, 1.7))));
            }
        RenderOptions.SetEdgeMode(group, EdgeMode.Aliased); // иначе между клетками видны швы
        group.ClipGeometry = new RectangleGeometry(new Rect(0, 0, 16, 10.2), 1.2, 1.2);
        var image = new DrawingImage(group); image.Freeze(); return image;
    }
}
