namespace AutoGameKit.Graph.Commands.Enums;

/// <summary>
/// Type of a command parameter. Decides the editor shown in the property panel and how the JSON
/// value is checked.
/// </summary>
public enum ParameterKind
{
    /// <summary>JSON string.</summary>
    String,

    /// <summary>JSON number without fraction.</summary>
    Integer,

    /// <summary>JSON number.</summary>
    Number,

    /// <summary>JSON true/false.</summary>
    Boolean,

    /// <summary>JSON string, one of <c>ParameterDefinition.EnumValues</c>.</summary>
    Enum,

    /// <summary>Milliseconds as a non-negative JSON integer.</summary>
    Duration,

    /// <summary>Template image: path relative to the project folder (<c>assets/...</c>).</summary>
    Template,

    /// <summary>JSON object <c>{"x","y","width","height"}</c> of integers, width and height &gt; 0.</summary>
    Region,

    /// <summary>JSON object <c>{"x","y"}</c> of integers.</summary>
    Point,

    /// <summary>Name of a variable declared by the module or the project.</summary>
    Variable,

    /// <summary>Name of a module of the project.</summary>
    Module,

    /// <summary>Expression text evaluated by Runtime (condition, value to assign).</summary>
    Expression,
}
