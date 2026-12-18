using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;

namespace Meridian.UI
{
    /// <summary>Dark and light palettes. Every control uses DynamicResource keys, so switching swaps the brushes live.</summary>
    public static class Theme
    {
        private static SolidColorBrush B(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));

        public static void Apply(ResourceDictionary rd, bool dark)
        {
            rd["Bg"] = B(dark ? "#14171C" : "#F5F7FA");
            rd["Surface"] = B(dark ? "#1C2128" : "#FFFFFF");
            rd["Surface2"] = B(dark ? "#262E38" : "#EAEFF6");
            rd["Line"] = B(dark ? "#313B48" : "#D5DCE7");
            rd["Text"] = B(dark ? "#E6EAF0" : "#1B2430");
            rd["Muted"] = B(dark ? "#8B95A5" : "#667285");
            rd["Accent"] = B(dark ? "#4C8DFF" : "#2F6FEB");
            rd["AccentText"] = B("#FFFFFF");
            rd["Danger"] = B("#E5484D");
            rd["Ok"] = B(dark ? "#3DD68C" : "#1F9D63");
            rd["Warn"] = B("#F5A524");
        }

        public static ResourceDictionary Styles()
        {
            return (ResourceDictionary)XamlReader.Parse(StylesXaml);
        }

        private const string StylesXaml = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                    xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>

  <Style TargetType='CheckBox'>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='Margin' Value='0,2'/>
  </Style>

  <Style TargetType='Button'>
    <Setter Property='Background' Value='{DynamicResource Surface2}'/>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='BorderBrush' Value='{DynamicResource Line}'/>
    <Setter Property='BorderThickness' Value='1'/>
    <Setter Property='Padding' Value='12,6'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Button'>
          <Border x:Name='bd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
                  BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='6' Padding='{TemplateBinding Padding}'>
            <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bd' Property='BorderBrush' Value='{DynamicResource Accent}'/></Trigger>
            <Trigger Property='IsEnabled' Value='False'><Setter TargetName='bd' Property='Opacity' Value='0.45'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key='Primary' TargetType='Button' BasedOn='{StaticResource {x:Type Button}}'>
    <Setter Property='Background' Value='{DynamicResource Accent}'/>
    <Setter Property='Foreground' Value='{DynamicResource AccentText}'/>
    <Setter Property='BorderBrush' Value='{DynamicResource Accent}'/>
    <Setter Property='FontWeight' Value='SemiBold'/>
  </Style>

  <Style TargetType='TextBox'>
    <Setter Property='Background' Value='{DynamicResource Surface}'/>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='CaretBrush' Value='{DynamicResource Text}'/>
    <Setter Property='BorderBrush' Value='{DynamicResource Line}'/>
    <Setter Property='BorderThickness' Value='1'/>
    <Setter Property='Padding' Value='8,6'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='TextBox'>
          <Border x:Name='bd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
                  BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='6'>
            <ScrollViewer x:Name='PART_ContentHost' Margin='{TemplateBinding Padding}'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='bd' Property='BorderBrush' Value='{DynamicResource Accent}'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType='PasswordBox'>
    <Setter Property='Background' Value='{DynamicResource Surface}'/>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='CaretBrush' Value='{DynamicResource Text}'/>
    <Setter Property='BorderBrush' Value='{DynamicResource Line}'/>
    <Setter Property='Padding' Value='8,6'/>
  </Style>

  <Style TargetType='ComboBoxItem'>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='Padding' Value='10,6'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ComboBoxItem'>
          <Border x:Name='bd' Background='Transparent' Padding='{TemplateBinding Padding}'>
            <ContentPresenter/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='bd' Property='Background' Value='{DynamicResource Surface2}'/></Trigger>
            <Trigger Property='IsSelected' Value='True'><Setter TargetName='bd' Property='Background' Value='{DynamicResource Surface2}'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType='ComboBox'>
    <Setter Property='Background' Value='{DynamicResource Surface}'/>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='BorderBrush' Value='{DynamicResource Line}'/>
    <Setter Property='Padding' Value='10,6'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ComboBox'>
          <Grid TextElement.Foreground='{DynamicResource Text}'>
            <ToggleButton ClickMode='Press' Focusable='False'
                          IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>
              <ToggleButton.Template>
                <ControlTemplate TargetType='ToggleButton'>
                  <Border Background='{DynamicResource Surface}' BorderBrush='{DynamicResource Line}' BorderThickness='1' CornerRadius='6'>
                    <Path Data='M0,0 L4,4 8,0' Stroke='{DynamicResource Muted}' StrokeThickness='1.6' HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,0,10,0'/>
                  </Border>
                </ControlTemplate>
              </ToggleButton.Template>
            </ToggleButton>
            <ContentPresenter IsHitTestVisible='False' Content='{TemplateBinding SelectionBoxItem}'
                              Margin='{TemplateBinding Padding}' VerticalAlignment='Center' HorizontalAlignment='Left'/>
            <Popup IsOpen='{TemplateBinding IsDropDownOpen}' Placement='Bottom' AllowsTransparency='True' Focusable='False'>
              <Border MinWidth='{TemplateBinding ActualWidth}' MaxHeight='320' Background='{DynamicResource Surface}'
                      BorderBrush='{DynamicResource Line}' BorderThickness='1' CornerRadius='6' Margin='0,4,0,0'>
                <ScrollViewer><StackPanel IsItemsHost='True'/></ScrollViewer>
              </Border>
            </Popup>
          </Grid>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType='ListBoxItem'>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='Padding' Value='8,5'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ListBoxItem'>
          <Border x:Name='bd' Background='Transparent' CornerRadius='4' Padding='{TemplateBinding Padding}'>
            <ContentPresenter/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bd' Property='Background' Value='{DynamicResource Surface2}'/></Trigger>
            <Trigger Property='IsSelected' Value='True'>
              <Setter TargetName='bd' Property='Background' Value='{DynamicResource Accent}'/>
              <Setter Property='Foreground' Value='{DynamicResource AccentText}'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType='ListBox'>
    <Setter Property='Background' Value='{DynamicResource Surface}'/>
    <Setter Property='BorderBrush' Value='{DynamicResource Line}'/>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
  </Style>

  <Style x:Key='Seg' TargetType='RadioButton'>
    <Setter Property='Foreground' Value='{DynamicResource Muted}'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='RadioButton'>
          <Border x:Name='bd' Background='Transparent' CornerRadius='5' Padding='10,3'>
            <ContentPresenter HorizontalAlignment='Center'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsChecked' Value='True'>
              <Setter TargetName='bd' Property='Background' Value='{DynamicResource Accent}'/>
              <Setter Property='Foreground' Value='{DynamicResource AccentText}'/>
            </Trigger>
            <Trigger Property='IsMouseOver' Value='True'>
              <Setter Property='Foreground' Value='{DynamicResource Text}'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>";
    }
}
