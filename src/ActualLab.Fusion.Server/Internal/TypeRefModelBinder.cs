using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ActualLab.Fusion.Server.Internal;

/// <summary>
/// An <see cref="IModelBinder"/> that binds <see cref="TypeRef"/> values from request data.
/// </summary>
public class TypeRefModelBinder : IModelBinder
{
    public Task BindModelAsync(ModelBindingContext bindingContext)
    {
        if (bindingContext is null)
            throw new ArgumentNullException(nameof(bindingContext));

        try {
            var sValue = bindingContext.ValueProvider.GetValue(bindingContext.ModelName).FirstValue;
            bindingContext.Result = sValue is null
                ? ModelBindingResult.Failed()
                : ModelBindingResult.Success(new TypeRef(sValue));
        }
        catch (Exception) {
            bindingContext.Result = ModelBindingResult.Failed();
        }
        return Task.CompletedTask;
    }
}
