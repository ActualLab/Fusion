using System.ComponentModel;
using ActualLab.Compliance;
using ActualLab.IO;
using ActualLab.Reflection;

namespace ActualLab.Tests.Serialization;

public class TypeConverterTest
{
    public static readonly TheoryData<object> Values = new() {
        new Symbol("a.b"),
        ByteString.FromStringAsUtf8("bytes"),
        new FilePath("dir/file.txt"),
        new TypeRef(typeof(List<int>)),
        new Moment(DateTimeExt.UnixEpoch.AddDays(1).AddTicks(1)),
        new JsonString("""{"a":1}"""),
    };

    [Theory]
    [MemberData(nameof(Values), DisableDiscoveryEnumeration = true)]
    public void TypeConverterShouldRoundTripThroughString(object value)
    {
        // arrange
        var converter = TypeDescriptor.GetConverter(value.GetType());

        // act
        var text = converter.ConvertToInvariantString(value);
        var result = converter.ConvertFromInvariantString(text!);

        // assert
        converter.CanConvertFrom(typeof(string)).Should().BeTrue();
        text.Should().NotBeNullOrEmpty();
        result.Should().Be(value);
    }

    [Fact]
    public void SanitizedStringTypeConverterShouldRoundTripRawValueForProperty()
    {
        // arrange
        var value = new SanitizedString<Sanitizers.Hidden>("secret");
        var property = TypeDescriptor.GetProperties(typeof(Holder))[nameof(Holder.Value)]!;
        var context = new PropertyContext(property);
        var converter = property.Converter;

        // act
        var text = converter.ConvertTo(context, null, value, typeof(string));
        var result = converter.ConvertFrom(context, null, text!);

        // assert
        converter.CanConvertFrom(context, typeof(string)).Should().BeTrue();
        text.Should().Be("secret");
        result.Should().Be(value);
    }

    // Nested types

    public sealed class Holder
    {
        public SanitizedString<Sanitizers.Hidden> Value { get; set; }
    }

    private sealed class PropertyContext(PropertyDescriptor property) : ITypeDescriptorContext
    {
        public IContainer? Container => null;
        public object? Instance => null;
        public PropertyDescriptor PropertyDescriptor => property;

        public bool OnComponentChanging() => true;
        public void OnComponentChanged() { }
        public object? GetService(Type serviceType) => null;
    }
}
