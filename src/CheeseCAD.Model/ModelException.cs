namespace CheeseCAD.Model;

/// <summary>A modelling error with a user-facing message (shown on the failing feature).</summary>
public sealed class ModelException(string message) : Exception(message);
