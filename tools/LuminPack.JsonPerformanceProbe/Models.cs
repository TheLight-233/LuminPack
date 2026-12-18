using LuminPack.Attribute;

namespace JsonPerformanceProbe;

[LuminPackable]
public sealed partial class Row
{
    public int Id;
    public string? Name;
    public long Created;
    public bool Visible;
    public double Score;
    public string? Description;
}

[LuminPackable]
public sealed partial class Point
{
    public int Id;
    public int X;
    public int Y;
    public int Z;
    public int R;
    public int G;
    public int B;
    public int A;
}

// Match the property names and nested shapes of the upstream benchmark documents.
[LuminPackable]
public sealed partial class GeoDocument
{
    public string? type;
    public Feature[]? features;
}

[LuminPackable]
public sealed partial class Feature
{
    public string? type;
    public Properties? properties;
    public Geometry? geometry;
}

[LuminPackable]
public sealed partial class Properties
{
    public string? name;
}

[LuminPackable]
public sealed partial class Geometry
{
    public string? type;
    public double[][][]? coordinates;
}

[LuminPackable]
public sealed partial class Poet
{
    public string? desc;
    public string? name;
    public string? id;
}

[LuminPackable]
public sealed partial class Catalog
{
    public Dictionary<string, string>? areaNames;
    public Dictionary<string, string>? audienceSubCategoryNames;
    public Dictionary<string, string>? blockNames;
    public Dictionary<string, Show>? events;
    public Performance[]? performances;
    public Dictionary<string, string>? seatCategoryNames;
    public Dictionary<string, string>? subTopicNames;
    public Dictionary<string, string>? subjectNames;
    public Dictionary<string, string>? topicNames;
    public Dictionary<string, int[]>? topicSubTopics;
    public Dictionary<string, string>? venueNames;
}

[LuminPackable]
public sealed partial class Show
{
    public string? description;
    public int id;
    public string? logo;
    public string? name;
    public int[]? subTopicIds;
    public string? subjectCode;
    public string? subtitle;
    public int[]? topicIds;
}

[LuminPackable]
public sealed partial class Performance
{
    public int eventId;
    public int id;
    public string? logo;
    public string? name;
    public Price[]? prices;
    public Category[]? seatCategories;
    public string? seatMapImage;
    public long start;
    public string? venueCode;
}

[LuminPackable]
public sealed partial class Price
{
    public int amount;
    public int audienceSubCategoryId;
    public int seatCategoryId;
}

[LuminPackable]
public sealed partial class Category
{
    public Area[]? areas;
    public int seatCategoryId;
}

[LuminPackable]
public sealed partial class Area
{
    public int areaId;
    public int[]? blockIds;
}
