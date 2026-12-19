module ide.code_components;

/// Which of the code's views a part of its chrome belongs to, and which part it is: a tab (from 0), a tab's cross (from
/// the most tabs a strip holds), or one of the strip's other parts (ide.code_tabs' CodePart*).
public component ViewSlot { uint view; uint index; }
