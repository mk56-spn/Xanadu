module ide.code_components;

/// Identifies a widget of the code panel: the view it belongs to, and its index in that view. Indices from 0 are tabs, from
/// MaxCodeTabs the tabs' close buttons, and then the Code…Part constants in ide.code_tabs.
public component ViewSlot { uint view; uint index; }
