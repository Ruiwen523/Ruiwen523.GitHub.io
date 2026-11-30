// Top-level statements come before the type declarations in this file.
const int maxRetries = 3;
var inferredCount = 3; // var is statically inferred as int, not dynamic.
Console.WriteLine($"const/var: maxRetries={maxRetries}, count={inferredCount}");

var firstPoint = new Point { X = 1 };
var secondPoint = firstPoint;
secondPoint.X = 9;
Console.WriteLine($"struct: first={firstPoint.X}, second={secondPoint.X}");

var firstCounter = new Counter { Count = 1 };
var secondCounter = firstCounter;
secondCounter.Count = 9;
Console.WriteLine($"class: first={firstCounter.Count}, second={secondCounter.Count}");

var original = new Person("Ada", 30, ["C#"]);
var changed = original with { Age = 31 };
changed.Tags.Add(".NET");
Console.WriteLine($"record: same={ReferenceEquals(original, changed)}");
Console.WriteLine($"record ages: original={original.Age}, changed={changed.Age}");
Console.WriteLine($"record shared tags: {original.Tags.Count}");

var firstValue = new ValuePoint(1);
var secondValue = firstValue;
secondValue.X = 9;
Console.WriteLine($"record struct: first={firstValue.X}, second={secondValue.X}");

string? nickname = null;
Console.WriteLine($"nullable length: {nickname?.Length ?? 0}");

Animal animal = new Dog();
Console.WriteLine($"virtual dispatch: {animal.Speak()}");
ISpeaker speaker = new Dog();
Console.WriteLine($"interface: {speaker.Describe()}");

List<int> numbers = [1, 2, 3];
IEnumerable<int> query = numbers.Where(number => number % 2 == 0);
List<int> snapshot = query.ToList();
numbers.Add(4);
Console.WriteLine($"LINQ deferred: {string.Join(",", query)}");
Console.WriteLine($"LINQ snapshot: {string.Join(",", snapshot)}");

var job = new Job();
EventHandler handler = (_, _) => Console.WriteLine("event: completed");
job.Completed += handler;
job.Run();
job.Completed -= handler;
job.Run(); // No subscriber remains, so there is no second event message.

public struct Point
{
    public int X { get; set; }
}

public sealed class Counter
{
    public int Count { get; set; }
}

// Positional properties of this record class are init-only.
// Tags is still a mutable list, and with copies its reference.
public record Person(string Name, int Age, List<string> Tags);

// A positional record struct is a value type with mutable properties by default.
public record struct ValuePoint(int X);

public class Animal
{
    public virtual string Speak() => "Animal";
}

public sealed class Dog : Animal, ISpeaker
{
    public override string Speak() => "Woof";
}

public interface ISpeaker
{
    string Speak();

    // Modern C# interfaces can supply a default implementation.
    string Describe() => "default implementation";
}

public sealed class Job
{
    public event EventHandler? Completed;

    // Only the publisher invokes this event.
    public void Run() => Completed?.Invoke(this, EventArgs.Empty);
}
