module editor.data_plot;

// The shader IDE's numeric plot (HostCore/Tools/ShaderEditing/DataPlotView.cs): a line or bar plot of up to 64 numeric
// samples the host sends from a watched buffer's reported window (`plotSamples`, x = value).
public component DataPlot {
    /// The samples shown, of those sent.
    float count;
    float lo;
    float hi = 1;
    /// 0 = line, 1 = bars.
    float kind;
}

inbox float4 plotSamples;
